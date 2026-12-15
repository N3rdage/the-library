using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BookTracker.Application.Formatting;
using BookTracker.Data.Models;
using BookTracker.Shared.Online;
using BookTracker.Web.Services.Covers;
using Microsoft.Extensions.Options;

namespace BookTracker.Web.Services;

public partial class BookLookupService(
    HttpClient http,
    ILogger<BookLookupService> logger,
    IOptions<TroveOptions> troveOptions) : IBookLookupService
{
    // How many of the best fitting works have their editions fetched, which
    // bounds one search to 1 + this many requests.
    public const int EditionWorksCap = 3;

    // How many editions of each such work are kept, the best fits to the hints.
    public const int EditionsPerWork = 5;

    public async Task<BookLookupResult?> LookupByIsbnAsync(string isbn, CancellationToken ct)
    {
        var cleanIsbn = new string(isbn.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (cleanIsbn.Length is not (10 or 13))
        {
            logger.LogInformation("ISBN lookup skipped — invalid length for {Isbn}", cleanIsbn);
            return null;
        }

        logger.LogInformation("ISBN lookup starting for {Isbn}", cleanIsbn);

        // Trove (National Library of Australia) sits last in the chain as a
        // coverage-of-last-resort for self-published / Australian titles that
        // Open Library and Google Books tend to miss. Skipped silently when
        // no API key is configured.
        var result = await TryOpenLibraryAsync(cleanIsbn, ct)
            ?? await TryGoogleBooksAsync(cleanIsbn, ct)
            ?? await TryTroveAsync(cleanIsbn, ct);

        if (result is null)
        {
            logger.LogWarning("ISBN lookup found no result from any provider for {Isbn}", cleanIsbn);
        }
        return result;
    }

    public async Task<IReadOnlyList<BookSearchCandidate>> SearchByTitleAuthorAsync(
        string? title, string? author, CancellationToken ct)
    {
        var t = title?.Trim() ?? "";
        var a = author?.Trim() ?? "";
        if (t.Length == 0 && a.Length == 0)
        {
            return [];
        }

        try
        {
            return await SearchWorksAsync(t, a, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Open Library title/author search failed for title={Title} author={Author}", t, a);
            return [];
        }
    }

    public async Task<IReadOnlyList<BookSearchCandidate>> SearchEditionCandidatesAsync(
        string? title, string? author, BookCandidateHints? hints, CancellationToken ct) =>
        (await SearchEditionsAsync(title, author, hints, ct)).Candidates;

    public async Task<EditionSearchResult> SearchEditionsAsync(
        string? title, string? author, BookCandidateHints? hints, CancellationToken ct)
    {
        var t = title?.Trim() ?? "";
        var a = author?.Trim() ?? "";
        if (t.Length == 0 && a.Length == 0)
        {
            return new EditionSearchResult([], [], []);
        }

        var effectiveHints = hints ?? new BookCandidateHints(t, a, null, null, null);
        var asks = new List<Task<(string Source, IReadOnlyList<BookSearchCandidate>? Candidates)>>
        {
            AskCatalogueAsync(BookSearchCandidate.OpenLibrarySource, t, a, async () =>
                await ExpandTopWorksAsync(await SearchWorksAsync(t, a, ct), effectiveHints, t, a, ct), ct),
            AskCatalogueAsync(BookSearchCandidate.GoogleBooksSource, t, a, () => SearchGoogleBooksAsync(t, a, ct), ct),
        };
        if (troveOptions.Value.ApiKey is { } key && !string.IsNullOrWhiteSpace(key))
        {
            asks.Add(AskCatalogueAsync(BookSearchCandidate.TroveSource, t, a, () => SearchTroveAsync(key, t, a, ct), ct));
        }
        else
        {
            logger.LogDebug("Trove skipped for title/author search — no API key configured");
        }

        var answers = await Task.WhenAll(asks);
        var catalogues = answers.Select(x => x.Candidates ?? []).ToList();
        return new EditionSearchResult(
            BookCandidateRanker.Rank(MergeWithoutDuplicates(catalogues), effectiveHints),
            answers.Where(x => x.Candidates is not null).Select(x => x.Source).ToList(),
            answers.Where(x => x.Candidates is null).Select(x => x.Source).ToList());
    }

    // One catalogue's part of a search. A timeout, a 5xx, a 429 or a network
    // error is tried once more. A failure that stays (other than the caller
    // cancelling) is logged and leaves that catalogue's share null, so the
    // others still show and the caller can say which did not answer.
    private async Task<(string Source, IReadOnlyList<BookSearchCandidate>? Candidates)> AskCatalogueAsync(
        string source, string title, string author,
        Func<Task<IReadOnlyList<BookSearchCandidate>>> search, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return (source, await search());
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var retry = attempt == 1 && IsTransient(ex);
                logger.LogWarning(ex, "{Source} title/author search failed for title={Title} author={Author} (will retry: {Retry})",
                    source, title, author, retry);
                if (!retry) return (source, null);
            }
        }
    }

    private static bool IsTransient(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } status } =>
            (int)status >= 500 || status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests,
        HttpRequestException => true,
        TaskCanceledException => true,
        _ => false,
    };

    // The catalogues' candidates in the order given (Open Library first, so
    // its copy of an edition, with the work key and editions link, is the one
    // kept). An edition is a duplicate of an earlier one with the same ISBN,
    // or of one from another catalogue with the same normalised title,
    // publisher and year; within one catalogue those can be different
    // printings (another format or edition statement), so both stay, unless
    // neither has an ISBN, they belong to the same work and every detail a
    // row shows is the same, in which case only the first is kept.
    private static List<BookSearchCandidate> MergeWithoutDuplicates(
        IReadOnlyList<IReadOnlyList<BookSearchCandidate>> catalogues)
    {
        var merged = new List<BookSearchCandidate>();
        var seenIsbns = new HashSet<string>();
        var seenIdenticalRows = new HashSet<string>();
        var editionSources = new Dictionary<string, string>();
        foreach (var candidate in catalogues.SelectMany(c => c))
        {
            if (!candidate.IsEdition)
            {
                merged.Add(candidate);
                continue;
            }

            var isbn = candidate.Isbn is { Length: > 0 } i ? i : null;
            var editionKeys = EditionDuplicateKeys(candidate);
            if (isbn is not null && seenIsbns.Contains(isbn)) continue;
            if (editionKeys.Any(k => editionSources.TryGetValue(k, out var source) && source != candidate.Source)) continue;
            if (isbn is null && !seenIdenticalRows.Add(IdenticalRowKey(candidate))) continue;

            if (isbn is not null) seenIsbns.Add(isbn);
            foreach (var key in editionKeys) editionSources.TryAdd(key, candidate.Source);
            merged.Add(candidate);
        }
        return merged;
    }

    private static List<string> EditionDuplicateKeys(BookSearchCandidate candidate)
    {
        var keys = new List<string>();
        var title = NormaliseForDuplicates(candidate.Title);
        if (title.Length > 0 && candidate.EarliestEditionYear is int year)
        {
            var publishers = candidate.Publishers is { Count: > 0 } p ? p.Select(NormaliseForDuplicates) : [""];
            keys.AddRange(publishers.Select(publisher => $"edition:{title}|{publisher}|{year}"));
        }
        return keys;
    }

    // The work and everything a row shows about one printing, so two
    // candidates with the same key would be indistinguishable on the page.
    private static string IdenticalRowKey(BookSearchCandidate candidate)
    {
        var publishers = string.Join(",", (candidate.Publishers ?? []).Select(NormaliseForDuplicates).Order(StringComparer.Ordinal));
        return string.Join("|",
            candidate.Source,
            candidate.WorkKey,
            NormaliseForDuplicates(candidate.Title),
            NormaliseForDuplicates(candidate.Subtitle),
            NormaliseForDuplicates(candidate.Author),
            publishers,
            candidate.EarliestEditionYear,
            candidate.LatestEditionYear,
            NormaliseForDuplicates(candidate.Format),
            NormaliseForDuplicates(candidate.EditionStatement),
            candidate.EditionNumber,
            candidate.CoverUrl);
    }

    private static string NormaliseForDuplicates(string? value) =>
        new string((value ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    // One volumes request for up to ten printings, as edition candidates.
    private async Task<IReadOnlyList<BookSearchCandidate>> SearchGoogleBooksAsync(string t, string a, CancellationToken ct)
    {
        var qParts = new List<string>();
        // Quoted, so the field scope covers every word of the value, not
        // just the first.
        if (t.Length > 0) qParts.Add($"intitle:\"{t.Replace("\"", "")}\"");
        if (a.Length > 0) qParts.Add($"inauthor:\"{a.Replace("\"", "")}\"");

        var url = $"https://www.googleapis.com/books/v1/volumes?q={Uri.EscapeDataString(string.Join(" ", qParts))}&maxResults=10";
        var doc = await http.GetFromJsonAsync<GoogleBooksResponse>(url, ct);
        var candidates = new List<BookSearchCandidate>();
        foreach (var item in doc?.Items ?? [])
        {
            var info = item.VolumeInfo;
            var title = NullIfBlank(info?.Title);
            if (info is null || title is null || string.IsNullOrWhiteSpace(item.Id)) continue;
            if (info.PrintType is not null && !string.Equals(info.PrintType, "BOOK", StringComparison.OrdinalIgnoreCase)) continue;

            var isbn = info.IndustryIdentifiers?
                .Where(i => i.Type is "ISBN_13" or "ISBN_10")
                .OrderByDescending(i => i.Type)
                .Select(i => FirstCleanIsbn([i.Identifier]))
                .FirstOrDefault(i => i is not null);
            var year = ParsePublishYear(info.PublishedDate);
            var cover = info.ImageLinks?.Thumbnail ?? info.ImageLinks?.SmallThumbnail;
            candidates.Add(new BookSearchCandidate(
                WorkKey: "",
                Title: title,
                Author: info.Authors is { Count: > 0 } ? string.Join(", ", info.Authors) : null,
                FirstPublishYear: null,
                EditionCount: null,
                CoverUrl: FirstAcceptableCoverUrl(BookSearchCandidate.GoogleBooksSource, isbn ?? item.Id, cover?.Replace("http://", "https://")),
                OpenLibraryUrl: null,
                Subtitle: NullIfBlank(info.Subtitle),
                Publishers: DistinctPublishers(info.Publisher is null ? null : [info.Publisher]),
                EarliestEditionYear: year,
                LatestEditionYear: year,
                EditionKey: $"gb:{item.Id}",
                Isbn: isbn,
                Source: BookSearchCandidate.GoogleBooksSource));
        }
        return candidates;
    }

    // One Trove work search for up to ten books, as edition candidates.
    private async Task<IReadOnlyList<BookSearchCandidate>> SearchTroveAsync(string key, string t, string a, CancellationToken ct)
    {
        var qParts = new List<string>();
        if (t.Length > 0) qParts.Add($"title:\"{EscapeLuceneValue(t)}\"");
        if (a.Length > 0) qParts.Add($"creator:\"{EscapeLuceneValue(a)}\"");
        var q = Uri.EscapeDataString(string.Join(" AND ", qParts));
        var url = $"https://api.trove.nla.gov.au/v3/result?q={q}&category=book&encoding=json&n=10&include=all&key={Uri.EscapeDataString(key)}";
        var doc = await http.GetFromJsonAsync<TroveResponse>(url, ct);
        var works = doc?.Category?
            .FirstOrDefault(c => string.Equals(c.Code, "book", StringComparison.OrdinalIgnoreCase))?
            .Records?.Work ?? [];

        var candidates = new List<BookSearchCandidate>();
        foreach (var work in works)
        {
            var title = NullIfBlank(work.Title);
            if (title is null || string.IsNullOrWhiteSpace(work.Id)) continue;

            var year = ParsePublishYear(work.Issued);
            candidates.Add(new BookSearchCandidate(
                WorkKey: "",
                Title: title,
                Author: TroveStringValues(work.Contributor).FirstOrDefault(),
                FirstPublishYear: null,
                EditionCount: null,
                CoverUrl: null,
                OpenLibraryUrl: null,
                EarliestEditionYear: year,
                LatestEditionYear: year,
                EditionKey: $"trove:{work.Id}",
                Source: BookSearchCandidate.TroveSource));
        }
        return candidates;
    }

    // One search.json request for up to ten works. Throws on a provider or
    // transport failure so each caller can log it and fall back.
    private async Task<List<BookSearchCandidate>> SearchWorksAsync(string t, string a, CancellationToken ct)
    {
        // Build a Lucene field-scoped query through the `q=` parameter.
        // The simpler `title=`/`author=` URL parameters do loose
        // word-by-word matching — `author=Martin Grant` matches any
        // document with "Martin" OR "Grant" in the author field, so
        // searching for an author called "Martin Grant" surfaces a
        // flood of unrelated authors with either name. The `q=`
        // parameter accepts Lucene syntax including `field:"phrase"`
        // for phrase matching, which is what users actually want
        // when typing a person's name. Caveat: single-word phrases
        // still behave like substring matches against the field
        // (e.g. `author:"Grant"` matches "Hugh Grant" AND "Martin
        // Grant") — phrase only constrains positional order, not
        // word boundaries.
        var qParts = new List<string>();
        if (t.Length > 0) qParts.Add($"title:\"{EscapeLuceneValue(t)}\"");
        if (a.Length > 0) qParts.Add($"author:\"{EscapeLuceneValue(a)}\"");
        var q = string.Join(" AND ", qParts);

        var query = new List<string>
        {
            $"q={Uri.EscapeDataString(q)}",
            // limit=10 keeps the UI manageable; fields= trims the response
            // payload (Open Library's default includes hundreds of fields
            // per row).
            "limit=10",
            // subtitle, publisher and publish_year describe the work's
            // editions, so look-alike candidates can be told apart
            // without a request per candidate.
            "fields=key,title,subtitle,author_name,first_publish_year,edition_count,cover_i,publisher,publish_year",
        };

        var url = $"https://openlibrary.org/search.json?{string.Join("&", query)}";
        var doc = await http.GetFromJsonAsync<OpenLibrarySearchResponse>(url, ct);
        if (doc?.Docs is null) return [];

        return doc.Docs
            .Where(d => !string.IsNullOrWhiteSpace(d.Title))
            .Select(d => new BookSearchCandidate(
                WorkKey: d.Key ?? "",
                Title: d.Title,
                Author: d.AuthorName is { Count: > 0 } ? string.Join(", ", d.AuthorName) : null,
                FirstPublishYear: d.FirstPublishYear,
                EditionCount: d.EditionCount,
                CoverUrl: d.CoverId is int id ? $"https://covers.openlibrary.org/b/id/{id}-M.jpg" : null,
                OpenLibraryUrl: string.IsNullOrEmpty(d.Key) ? null : $"https://openlibrary.org{d.Key}/editions",
                Subtitle: string.IsNullOrWhiteSpace(d.Subtitle) ? null : d.Subtitle.Trim(),
                Publishers: DistinctPublishers(d.Publisher),
                EarliestEditionYear: d.PublishYear is { Count: > 0 } years ? years.Min() : null,
                LatestEditionYear: d.PublishYear is { Count: > 0 } latest ? latest.Max() : null))
            .ToList();
    }

    // Turns the best fitting works into their edition candidates, since a work
    // cannot match a printing. A work whose editions cannot be fetched or hold
    // nothing usable stays as its work candidate.
    private async Task<IReadOnlyList<BookSearchCandidate>> ExpandTopWorksAsync(
        List<BookSearchCandidate> works, BookCandidateHints hints, string title, string author, CancellationToken ct)
    {
        var top = BookCandidateRanker.Rank(works, new BookCandidateHints(title, author, null, null, null))
            .Where(w => IsOpenLibraryWorkKey(w.WorkKey))
            .Take(EditionWorksCap)
            .ToList();

        var expanded = await Task.WhenAll(top.Select(w => EditionCandidatesAsync(w, hints, ct)));

        var result = new List<BookSearchCandidate>();
        var replaced = new HashSet<string>();
        for (var i = 0; i < top.Count; i++)
        {
            if (expanded[i].Count == 0) continue;
            result.AddRange(expanded[i]);
            replaced.Add(top[i].WorkKey);
        }
        result.AddRange(works.Where(w => !replaced.Contains(w.WorkKey)));
        return result;
    }

    private async Task<IReadOnlyList<BookSearchCandidate>> EditionCandidatesAsync(
        BookSearchCandidate work, BookCandidateHints hints, CancellationToken ct)
    {
        try
        {
            var entries = await FetchWorkEditionEntriesAsync(work.WorkKey, ct);
            var candidates = new List<BookSearchCandidate>();
            foreach (var entry in entries)
            {
                var title = NullIfBlank(entry.Title);
                var publishers = DistinctPublishers(entry.Publishers?.Where(p => p is not null).Select(p => p!).ToList());
                var year = ParsePublishYear(entry.PublishDate);
                if (entry.Key is null || (title is null && publishers.Count == 0 && year is null)) continue;

                var statement = NullIfBlank(entry.EditionName);
                var coverId = entry.Covers?.FirstOrDefault() ?? 0;
                candidates.Add(work with
                {
                    Title = title ?? work.Title,
                    Subtitle = NullIfBlank(entry.Subtitle) ?? work.Subtitle,
                    Publishers = publishers,
                    EarliestEditionYear = year,
                    LatestEditionYear = year,
                    EditionCount = null,
                    CoverUrl = coverId > 0 ? $"https://covers.openlibrary.org/b/id/{coverId}-M.jpg" : work.CoverUrl,
                    EditionKey = entry.Key,
                    Isbn = FirstCleanIsbn(entry.Isbn13) ?? FirstCleanIsbn(entry.Isbn10),
                    Format = NullIfBlank(entry.PhysicalFormat),
                    EditionStatement = statement,
                    EditionNumber = EditionStatementParser.ParseNumber(statement),
                });
            }

            return BookCandidateRanker.Rank(candidates, hints).Take(EditionsPerWork).ToList();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Open Library editions lookup failed for work {WorkKey}", work.WorkKey);
            return [];
        }
    }

    // The first four-digit year in a publish date such as "1963", "March 1963"
    // or "Oct 12, 1963"; null when there is none.
    internal static int? ParsePublishYear(string? publishDate)
    {
        if (publishDate is null) return null;
        foreach (Match m in YearRegex().Matches(publishDate))
        {
            var year = int.Parse(m.Value);
            if (year is >= 1450 and <= 2100) return year;
        }
        return null;
    }

    [GeneratedRegex(@"(?<![0-9])[0-9]{4}(?![0-9])")]
    private static partial Regex YearRegex();

    // The raw editions of an Open Library work (key of the form /works/OL..W),
    // shared by Bookshelf's edition list and the title search. Throws on a
    // provider or transport failure so each caller can log it its own way.
    private async Task<List<OpenLibraryEditionEntry>> FetchWorkEditionEntriesAsync(string workKey, CancellationToken ct)
    {
        var id = workKey["/works/".Length..];
        var url = $"https://openlibrary.org/works/{id}/editions.json?limit=50";
        var doc = await http.GetFromJsonAsync<OpenLibraryEditionsResponse>(url, ct);
        return doc?.Entries ?? [];
    }

    // Open Library lists a publisher once per spelling it has seen, so the
    // same house can appear with different case or stray spaces.
    private static IReadOnlyList<string> DistinctPublishers(List<string>? publishers) =>
        publishers is null
            ? []
            : publishers
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

    public async Task<IReadOnlyList<OnlineAuthorWork>> GetAuthorWorksAsync(string author, CancellationToken ct)
    {
        var a = author?.Trim() ?? "";
        if (a.Length == 0) return [];

        try
        {
            // Same field-scoped phrase as SearchByTitleAuthorAsync, so
            // "Martin Grant" does not match every Martin. sort=editions is
            // Open Library's most-editions-first order: the well-known books
            // lead and the 100-row cap drops the obscure tail rather than a
            // random slice.
            var query = new List<string>
            {
                $"q={Uri.EscapeDataString($"author:\"{EscapeLuceneValue(a)}\"")}",
                "limit=100",
                "fields=key,title,first_publish_year,edition_count,cover_i",
                "sort=editions",
            };

            var url = $"https://openlibrary.org/search.json?{string.Join("&", query)}";
            var doc = await http.GetFromJsonAsync<OpenLibrarySearchResponse>(url, ct);
            if (doc?.Docs is null) return [];

            // Re-sorted here too (stable, so ties keep Open Library's order)
            // because the phone renders the list as given and the sort
            // parameter is the provider's to change.
            return doc.Docs
                .Where(d => !string.IsNullOrWhiteSpace(d.Key))
                .OrderByDescending(d => d.EditionCount ?? 0)
                .Select(d => new OnlineAuthorWork(
                    WorkKey: d.Key!,
                    Title: d.Title,
                    FirstPublishYear: d.FirstPublishYear,
                    CoverUrl: d.CoverId is int id ? $"https://covers.openlibrary.org/b/id/{id}-M.jpg" : null,
                    EditionCount: d.EditionCount,
                    OwnedBookId: null))
                .ToList();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Open Library author works search failed for author={Author}", a);
            return [];
        }
    }

    public async Task<IReadOnlyList<OnlineEdition>> GetWorkEditionsAsync(string workKey, CancellationToken ct)
    {
        if (!IsOpenLibraryWorkKey(workKey)) return [];

        try
        {
            var editions = new List<OnlineEdition>();
            foreach (var entry in await FetchWorkEditionEntriesAsync(workKey, ct))
            {
                var isbn = FirstCleanIsbn(entry.Isbn13) ?? FirstCleanIsbn(entry.Isbn10);
                var title = NullIfBlank(entry.Title);
                var publisher = entry.Publishers?.Select(NullIfBlank).FirstOrDefault(p => p is not null);

                // Without an ISBN the phone can neither match nor scan the
                // edition, so it is worth listing only when it can be told apart.
                if (isbn is null && (title is null || publisher is null)) continue;

                var coverId = entry.Covers?.FirstOrDefault() ?? 0;
                var coverUrl = coverId > 0
                    ? $"https://covers.openlibrary.org/b/id/{coverId}-M.jpg"
                    : isbn is not null ? $"https://covers.openlibrary.org/b/isbn/{isbn}-M.jpg" : null;

                editions.Add(new OnlineEdition(
                    Isbn: isbn,
                    Title: title,
                    Publisher: publisher,
                    PublishDate: entry.PublishDate,
                    Format: entry.PhysicalFormat,
                    CoverUrl: coverUrl,
                    OwnedBookId: null));
            }
            return editions;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Open Library work editions lookup failed for work {WorkKey}", workKey);
            return [];
        }
    }

    /// <summary>True for an Open Library work key of the form
    /// <c>/works/OL45804W</c>. The work-editions endpoint uses it too, so its
    /// 400 and this service's no-call agree on what a key is.</summary>
    internal static bool IsOpenLibraryWorkKey(string? workKey) =>
        workKey is not null && WorkKeyRegex().IsMatch(workKey);

    // [0-9] and \z rather than \d and $: \d takes any Unicode digit and $
    // allows a trailing newline, neither of which belongs in the request URL.
    [GeneratedRegex(@"^/works/OL[0-9]+W\z")]
    private static partial Regex WorkKeyRegex();

    private static string? FirstCleanIsbn(List<string?>? isbns) =>
        isbns?
            .Select(i => new string((i ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant())
            .FirstOrDefault(i => i.Length > 0);

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Escape the two characters Lucene treats specially *inside*
    /// a phrase: backslash and double-quote. Other Lucene metacharacters
    /// (parentheses, plus, minus, braces, brackets, asterisk, question,
    /// colon, caret, tilde, pipe, ampersand, bang) lose their special
    /// meaning inside double-quoted phrases, so they don't need escaping
    /// here. Names of real authors / titles rarely contain `"` or `\`,
    /// but defensive escaping costs us nothing.</summary>
    private static string EscapeLuceneValue(string value) =>
        value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private async Task<BookLookupResult?> TryOpenLibraryAsync(string isbn, CancellationToken ct)
    {
        try
        {
            var url = $"https://openlibrary.org/api/books?bibkeys=ISBN:{isbn}&format=json&jscmd=data";
            var doc = await http.GetFromJsonAsync<Dictionary<string, OpenLibraryBook>>(url, ct);
            if (doc is null || !doc.TryGetValue($"ISBN:{isbn}", out var book))
            {
                logger.LogDebug("Open Library returned no record for ISBN {Isbn}", isbn);
                return null;
            }

            var genres = (book.Subjects ?? [])
                .Select(s => s.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(CleanGenre)
                .Where(n => n is not null)
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(10)
                .ToList();

            var (olDate, olPrecision) = ParseLooseDate(book.PublishDate);
            // Series lives in the `jscmd=details` view, not the `jscmd=data`
            // curated view we hit above — so this is a separate call. Failure
            // here is non-fatal: the result still returns with Series=null and
            // the suggestion banner falls back to local title/author matching.
            var details = await TryFetchOpenLibraryDetailsAsync(isbn, ct);
            // The edition's own description when it has one, else the work's.
            var description = details.Description
                ?? (IsOpenLibraryWorkKey(details.WorkKey) ? await TryFetchOpenLibraryWorkDescriptionAsync(details.WorkKey!, ct) : null);
            return new BookLookupResult(
                Isbn: isbn,
                Title: book.Title,
                Subtitle: book.Subtitle,
                Author: book.Authors?.FirstOrDefault()?.Name,
                Publisher: book.Publishers?.FirstOrDefault()?.Name,
                GenreCandidates: genres,
                DatePrinted: olDate,
                CoverUrl: FirstAcceptableCoverUrl(
                    "Open Library", isbn,
                    book.Cover?.Large, book.Cover?.Medium, $"https://covers.openlibrary.org/b/isbn/{isbn}-L.jpg"),
                Source: "Open Library",
                Format: BookFormatNormalizer.Normalize(book.PhysicalFormat, book.PhysicalDimensions),
                DatePrintedPrecision: olPrecision,
                Series: details.Series,
                SeriesNumber: details.SeriesNumber,
                SeriesNumberRaw: details.SeriesNumberRaw,
                WorkKey: details.WorkKey,
                Description: description,
                DescriptionSource: description is null ? SynopsisSource.None : SynopsisSource.OpenLibrary);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Open Library lookup failed for ISBN {Isbn}", isbn);
            return null;
        }
    }

    // The series and the work key both come from the `jscmd=details` view.
    private async Task<OpenLibraryDetailsHit> TryFetchOpenLibraryDetailsAsync(string isbn, CancellationToken ct)
    {
        try
        {
            var url = $"https://openlibrary.org/api/books?bibkeys=ISBN:{isbn}&format=json&jscmd=details";
            var doc = await http.GetFromJsonAsync<Dictionary<string, OpenLibraryDetailsWrapper>>(url, ct);
            if (doc is null || !doc.TryGetValue($"ISBN:{isbn}", out var wrapper) || wrapper.Details is null)
            {
                return OpenLibraryDetailsHit.None;
            }
            var (name, number, numberRaw) = ParseOpenLibrarySeries(wrapper.Details.Series);
            var workKey = wrapper.Details.Works?
                .Select(w => w.Key?.Trim())
                .FirstOrDefault(k => !string.IsNullOrEmpty(k));
            return new OpenLibraryDetailsHit(name, number, numberRaw, workKey, OpenLibraryDescription(wrapper.Details.Description));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Open Library details lookup failed for ISBN {Isbn}", isbn);
            return OpenLibraryDetailsHit.None;
        }
    }

    // The work record is a second, best-effort call: a failure leaves the
    // lookup without a description rather than failing it.
    private async Task<string?> TryFetchOpenLibraryWorkDescriptionAsync(string workKey, CancellationToken ct)
    {
        try
        {
            var work = await http.GetFromJsonAsync<OpenLibraryWorkRecord>($"https://openlibrary.org{workKey}.json", ct);
            return OpenLibraryDescription(work?.Description ?? default);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Open Library work lookup failed for work {WorkKey}", workKey);
            return null;
        }
    }

    // Open Library gives a description as a plain string or as an object
    // { "type": "/type/text", "value": "..." }.
    private static string? OpenLibraryDescription(JsonElement description) => SynopsisCleaner.Clean(description.ValueKind switch
    {
        JsonValueKind.String => description.GetString(),
        JsonValueKind.Object when description.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String => value.GetString(),
        _ => null,
    });

    private sealed record OpenLibraryDetailsHit(string? Series, int? SeriesNumber, string? SeriesNumberRaw, string? WorkKey, string? Description)
    {
        public static readonly OpenLibraryDetailsHit None = new(null, null, null, null, null);
    }

    private async Task<BookLookupResult?> TryGoogleBooksAsync(string isbn, CancellationToken ct)
    {
        try
        {
            var url = $"https://www.googleapis.com/books/v1/volumes?q=isbn:{isbn}";
            var doc = await http.GetFromJsonAsync<GoogleBooksResponse>(url, ct);
            var item = doc?.Items?.FirstOrDefault()?.VolumeInfo;
            if (item is null)
            {
                logger.LogDebug("Google Books returned no record for ISBN {Isbn}", isbn);
                return null;
            }

            var genres = (item.Categories ?? [])
                .SelectMany(c => c.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Select(CleanGenre)
                .Where(n => n is not null)
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(10)
                .ToList();

            var cover = item.ImageLinks?.Thumbnail?.Replace("http://", "https://")
                ?? item.ImageLinks?.SmallThumbnail?.Replace("http://", "https://");

            var (gbDate, gbPrecision) = ParseLooseDate(item.PublishedDate);
            var gbDescription = SynopsisCleaner.Clean(item.Description);
            return new BookLookupResult(
                Isbn: isbn,
                Title: item.Title,
                Subtitle: item.Subtitle,
                Author: item.Authors?.FirstOrDefault(),
                Publisher: item.Publisher,
                GenreCandidates: genres,
                DatePrinted: gbDate,
                CoverUrl: FirstAcceptableCoverUrl("Google Books", isbn, cover),
                Source: "Google Books",
                DatePrintedPrecision: gbPrecision,
                Description: gbDescription,
                DescriptionSource: gbDescription is null ? SynopsisSource.None : SynopsisSource.GoogleBooks);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Google Books lookup failed for ISBN {Isbn}", isbn);
            return null;
        }
    }

    private async Task<BookLookupResult?> TryTroveAsync(string isbn, CancellationToken ct)
    {
        var key = troveOptions.Value.ApiKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            logger.LogDebug("Trove skipped for ISBN {Isbn} — no API key configured", isbn);
            return null;
        }

        try
        {
            // include=all pulls in subject + contributor so we can map genres
            // and author. n=1 because we only care about the top match.
            var query = Uri.EscapeDataString($"isbn:{isbn}");
            var url = $"https://api.trove.nla.gov.au/v3/result?q={query}&category=book&encoding=json&n=1&include=all&key={Uri.EscapeDataString(key)}";
            var doc = await http.GetFromJsonAsync<TroveResponse>(url, ct);
            var work = doc?.Category?
                .FirstOrDefault(c => string.Equals(c.Code, "book", StringComparison.OrdinalIgnoreCase))?
                .Records?.Work?.FirstOrDefault();
            if (work is null || string.IsNullOrWhiteSpace(work.Title))
            {
                logger.LogDebug("Trove returned no record for ISBN {Isbn}", isbn);
                return null;
            }

            // Trove v3 returns multi-valued fields as arrays but occasionally
            // falls back to a single string when there's only one value — the
            // helper flattens both shapes.
            var author = TroveStringValues(work.Contributor).FirstOrDefault();
            var genres = TroveStringValues(work.Subject)
                .Select(CleanGenre)
                .Where(n => n is not null)
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(10)
                .ToList();
            var (date, precision) = ParseLooseDate(work.Issued);
            var troveDescription = SynopsisCleaner.Clean(TroveStringValues(work.Abstract).FirstOrDefault());

            return new BookLookupResult(
                Isbn: isbn,
                Title: work.Title,
                Subtitle: null,
                Author: author,
                Publisher: null,
                GenreCandidates: genres,
                DatePrinted: date,
                CoverUrl: null,
                Source: "Trove",
                DatePrintedPrecision: precision,
                Description: troveDescription,
                DescriptionSource: troveDescription is null ? SynopsisSource.None : SynopsisSource.Trove);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Trove lookup failed for ISBN {Isbn}", isbn);
            return null;
        }
    }

    private static IEnumerable<string> TroveStringValues(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var s = element.GetString();
                if (!string.IsNullOrWhiteSpace(s)) yield return s;
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var str = item.GetString();
                        if (!string.IsNullOrWhiteSpace(str)) yield return str;
                    }
                }
                break;
        }
    }

    private static string? CleanGenre(string raw) => GenreCandidateCleaner.Clean(raw);

    // Returns the first provider cover URL the cover mirror would fetch, trimmed,
    // or null when none qualifies; each refused candidate is dropped with a Debug
    // log, so the lookup never prefills a cover field with a URL the form would
    // not save. internal so the all-refused case is unit-testable.
    internal string? FirstAcceptableCoverUrl(string provider, string isbn, params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            var trimmed = candidate.Trim();
            var refusal = CoverFetchPolicy.Validate(trimmed);
            if (refusal is null) return trimmed;

            logger.LogDebug("Dropped cover URL from {Provider} for ISBN {Isbn}: {Reason}", provider, isbn, refusal);
        }
        return null;
    }

    /// <summary>
    /// Parses Open Library's free-text `series` field into a name, integer
    /// order, and raw order string. Real-world examples:
    /// <list type="bullet">
    ///   <item><description><c>"Discworld"</c> → ("Discworld", null, null)</description></item>
    ///   <item><description><c>"Discworld -- 5"</c> → ("Discworld", 5, "5")</description></item>
    ///   <item><description><c>"Foundation series ; bk. 1"</c> → ("Foundation series", 1, "1")</description></item>
    ///   <item><description><c>"The Wheel of Time #5.5"</c> → ("The Wheel of Time", null, "5.5")</description></item>
    /// </list>
    /// Non-integer orders ("5.5", "1A") leave <see cref="BookLookupResult.SeriesNumber"/>
    /// null (the current model can only store integer order — see the follow-up
    /// TODO "Support non-integer / hierarchical SeriesOrder") but preserve the
    /// raw string so the suggestion message can surface it for manual entry.
    /// </summary>
    internal static (string? Name, int? Number, string? NumberRaw) ParseOpenLibrarySeries(IList<string>? series)
    {
        var raw = series?.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))?.Trim();
        if (string.IsNullOrWhiteSpace(raw)) return (null, null, null);

        // Pattern A: "Name <separator> <number>" where separator is one of
        // -- / # / ; / , optionally followed by a "bk."/"book"/"vol."/"volume"/"no."/"pt."
        // marker. Captures the trailing number — supports decimals so "5.5"
        // surfaces in the raw column without truncation.
        var separatorMatch = SeriesSeparatorRegex().Match(raw);
        if (separatorMatch.Success)
        {
            var name = separatorMatch.Groups[1].Value.Trim().TrimEnd(';', ',', '-').Trim();
            var rawNum = separatorMatch.Groups[2].Value;
            var intNum = int.TryParse(rawNum, out var n) ? n : (int?)null;
            return (string.IsNullOrWhiteSpace(name) ? null : name, intNum, rawNum);
        }

        // Pattern B: trailing space then number, e.g. "Discworld 5".
        var trailingMatch = SeriesTrailingNumberRegex().Match(raw);
        if (trailingMatch.Success)
        {
            var name = trailingMatch.Groups[1].Value.Trim();
            var rawNum = trailingMatch.Groups[2].Value;
            var intNum = int.TryParse(rawNum, out var n) ? n : (int?)null;
            return (string.IsNullOrWhiteSpace(name) ? null : name, intNum, rawNum);
        }

        // No number — full string is the series name.
        return (raw, null, null);
    }

    [GeneratedRegex(@"^(.+?)\s*(?:--|#|;\s*(?:bk\.?|book|vol\.?|volume|no\.?|pt\.?|part)?|,\s*(?:bk\.?|book|vol\.?|volume|no\.?|pt\.?|part)?)\s*(\d+(?:\.\d+)?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex SeriesSeparatorRegex();

    [GeneratedRegex(@"^(.+?)\s+(\d+(?:\.\d+)?)\s*$")]
    private static partial Regex SeriesTrailingNumberRegex();

    // Open Library / Google Books often only give a year ("1934") so we
    // route through the same partial-date parser used by the form inputs
    // — the precision is then carried alongside the DateOnly so the UI
    // doesn't render "1 Jan 1934" for a year-only source.
    private static (DateOnly?, DatePrecision) ParseLooseDate(string? raw)
    {
        var pd = PartialDateParser.TryParse(raw);
        if (pd is { Date: DateOnly d }) return (d, pd.Precision);

        // Last-resort year fallback: many records have noise like "1934, c1932"
        // — try the leading 4 digits.
        if (!string.IsNullOrWhiteSpace(raw)
            && int.TryParse(raw[..Math.Min(4, raw.Length)], out var year)
            && year is >= 1400 and <= 2999)
        {
            return (new DateOnly(year, 1, 1), DatePrecision.Year);
        }

        return (null, DatePrecision.Day);
    }

    private sealed class OpenLibraryBook
    {
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("subtitle")] public string? Subtitle { get; set; }
        [JsonPropertyName("authors")] public List<OpenLibraryAuthor>? Authors { get; set; }
        [JsonPropertyName("publishers")] public List<OpenLibraryPublisher>? Publishers { get; set; }
        [JsonPropertyName("subjects")] public List<OpenLibrarySubject>? Subjects { get; set; }
        [JsonPropertyName("publish_date")] public string? PublishDate { get; set; }
        [JsonPropertyName("cover")] public OpenLibraryCover? Cover { get; set; }
        [JsonPropertyName("physical_format")] public string? PhysicalFormat { get; set; }
        [JsonPropertyName("physical_dimensions")] public string? PhysicalDimensions { get; set; }
    }

    // The `jscmd=details` view wraps the Edition's raw record under `details`.
    // Used only for the `series` and `works` fields — everything else parses from the
    // friendlier `jscmd=data` shape (OpenLibraryBook above).
    private sealed class OpenLibraryDetailsWrapper
    {
        [JsonPropertyName("details")] public OpenLibraryDetails? Details { get; set; }
    }
    private sealed class OpenLibraryDetails
    {
        // Free-text strings — entries like "Discworld", "Discworld -- 5",
        // or "Foundation series ; bk. 1". Parsed via ParseOpenLibrarySeries.
        [JsonPropertyName("series")] public List<string>? Series { get; set; }
        // The edition's works, e.g. [{ "key": "/works/OL45804W" }]; the first
        // becomes BookLookupResult.WorkKey.
        [JsonPropertyName("works")] public List<OpenLibraryWorkRef>? Works { get; set; }
        [JsonPropertyName("description")] public JsonElement Description { get; set; }
    }
    private sealed class OpenLibraryWorkRecord
    {
        [JsonPropertyName("description")] public JsonElement? Description { get; set; }
    }
    private sealed class OpenLibraryWorkRef { [JsonPropertyName("key")] public string? Key { get; set; } }

    // GET /works/{id}/editions.json: one entry per edition of the work.
    private sealed class OpenLibraryEditionsResponse
    {
        [JsonPropertyName("entries")] public List<OpenLibraryEditionEntry>? Entries { get; set; }
    }
    private sealed class OpenLibraryEditionEntry
    {
        [JsonPropertyName("key")] public string? Key { get; set; }
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("subtitle")] public string? Subtitle { get; set; }
        [JsonPropertyName("edition_name")] public string? EditionName { get; set; }
        [JsonPropertyName("publishers")] public List<string?>? Publishers { get; set; }
        [JsonPropertyName("publish_date")] public string? PublishDate { get; set; }
        [JsonPropertyName("physical_format")] public string? PhysicalFormat { get; set; }
        [JsonPropertyName("isbn_13")] public List<string?>? Isbn13 { get; set; }
        [JsonPropertyName("isbn_10")] public List<string?>? Isbn10 { get; set; }
        [JsonPropertyName("covers")] public List<long>? Covers { get; set; }
    }
    private sealed class OpenLibraryAuthor { [JsonPropertyName("name")] public string? Name { get; set; } }
    private sealed class OpenLibraryPublisher { [JsonPropertyName("name")] public string? Name { get; set; } }
    private sealed class OpenLibrarySubject { [JsonPropertyName("name")] public string Name { get; set; } = ""; }
    private sealed class OpenLibraryCover
    {
        [JsonPropertyName("small")] public string? Small { get; set; }
        [JsonPropertyName("medium")] public string? Medium { get; set; }
        [JsonPropertyName("large")] public string? Large { get; set; }
    }

    private sealed class GoogleBooksResponse { [JsonPropertyName("items")] public List<GoogleBooksItem>? Items { get; set; } }
    private sealed class GoogleBooksItem { [JsonPropertyName("id")] public string? Id { get; set; } [JsonPropertyName("volumeInfo")] public GoogleVolumeInfo? VolumeInfo { get; set; } }
    private sealed class GoogleVolumeInfo
    {
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("subtitle")] public string? Subtitle { get; set; }
        [JsonPropertyName("authors")] public List<string>? Authors { get; set; }
        [JsonPropertyName("publisher")] public string? Publisher { get; set; }
        [JsonPropertyName("categories")] public List<string>? Categories { get; set; }
        [JsonPropertyName("publishedDate")] public string? PublishedDate { get; set; }
        [JsonPropertyName("description")] public string? Description { get; set; }
        [JsonPropertyName("imageLinks")] public GoogleImageLinks? ImageLinks { get; set; }
        [JsonPropertyName("printType")] public string? PrintType { get; set; }
        [JsonPropertyName("industryIdentifiers")] public List<GoogleIndustryIdentifier>? IndustryIdentifiers { get; set; }
    }
    private sealed class GoogleIndustryIdentifier
    {
        [JsonPropertyName("type")] public string? Type { get; set; }
        [JsonPropertyName("identifier")] public string? Identifier { get; set; }
    }
    private sealed class GoogleImageLinks
    {
        [JsonPropertyName("smallThumbnail")] public string? SmallThumbnail { get; set; }
        [JsonPropertyName("thumbnail")] public string? Thumbnail { get; set; }
    }

    private sealed class OpenLibrarySearchResponse
    {
        [JsonPropertyName("docs")] public List<OpenLibrarySearchDoc>? Docs { get; set; }
    }
    private sealed class OpenLibrarySearchDoc
    {
        [JsonPropertyName("key")] public string? Key { get; set; }
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("author_name")] public List<string>? AuthorName { get; set; }
        [JsonPropertyName("first_publish_year")] public int? FirstPublishYear { get; set; }
        [JsonPropertyName("edition_count")] public int? EditionCount { get; set; }
        [JsonPropertyName("cover_i")] public int? CoverId { get; set; }
        [JsonPropertyName("subtitle")] public string? Subtitle { get; set; }
        [JsonPropertyName("publisher")] public List<string>? Publisher { get; set; }
        [JsonPropertyName("publish_year")] public List<int>? PublishYear { get; set; }
    }

    private sealed class TroveResponse
    {
        [JsonPropertyName("category")] public List<TroveCategory>? Category { get; set; }
    }
    private sealed class TroveCategory
    {
        [JsonPropertyName("code")] public string? Code { get; set; }
        [JsonPropertyName("records")] public TroveRecords? Records { get; set; }
    }
    private sealed class TroveRecords
    {
        [JsonPropertyName("total")] public int Total { get; set; }
        [JsonPropertyName("work")] public List<TroveWork>? Work { get; set; }
    }
    private sealed class TroveWork
    {
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("issued")] public string? Issued { get; set; }
        // contributor / subject arrive as either a single string or an array;
        // JsonElement lets TroveStringValues normalise both shapes.
        [JsonPropertyName("contributor")] public JsonElement Contributor { get; set; }
        [JsonPropertyName("subject")] public JsonElement Subject { get; set; }
        [JsonPropertyName("abstract")] public JsonElement Abstract { get; set; }
    }
}
