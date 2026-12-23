using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy.Genres;

/// <summary>
/// The <see cref="TidyProposalKind.BookGenres"/> strategy: one suggestion per
/// book for the genres of its works.
///
/// Order: the books <see cref="BookGenreRules"/> flags (no genre, a genre
/// beside its own ancestor, fiction genres on a non-fiction book or the
/// reverse) come first, by id, then every other book by id. The run's book
/// limit therefore takes the flagged books first and then a stretch of the
/// rest, the same stretch each time.
///
/// Examine: the rules run first and need no AI. Then one
/// <c>SuggestBookGenresAsync</c> call, for flagged and sampled books alike,
/// which judges the book from its title, subtitle, author, synopsis,
/// first-published year, series and current genres and answers with no genres
/// when it does not know the book and those facts do not settle it. Only
/// names that are in the taxonomy are kept. A non-empty answer is the proposed
/// set for the book's first work; every work then loses a genre whose own
/// ancestor it also carries. No proposal when that leaves every work as it
/// is. The payload is <see cref="BookGenresPayload"/> and holds only the works
/// that change.
///
/// A book with a waiting <c>AuthorGenreSpread</c> proposal is left out of the
/// list, so it does not use up the run's book limit, and gets no proposal, so
/// two suggestions never wait for the same book.
///
/// Reason: when the proposed set is what the ancestor rule alone gives, the
/// reason names each genre removed and the sub-genre that implies it, with no
/// AI prose; when the AI's suggestion changed the set, the reason is the AI's
/// reasoning, after the rule finding if there is one.
/// </summary>
public sealed class BookGenresTidyStrategy(IDispatcher dispatcher, IAIAssistantService ai) : ITidyStrategy
{
    private const int FlaggedConfidence = 80;
    private const int SampledConfidence = 55;

    private IReadOnlyDictionary<int, TaxonomyGenre>? _taxonomy;

    public TidyProposalKind Kind => TidyProposalKind.BookGenres;

    public async Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct)
    {
        var taxonomy = await GetTaxonomyAsync(ct);
        var overview = await dispatcher.Query(new GetBookGenreOverview(), ct);
        var waiting = await dispatcher.Query(new GetBookIdsWithWaitingProposal(TidyProposalKind.AuthorGenreSpread), ct);

        var flagged = new List<int>();
        var rest = new List<int>();
        foreach (var book in overview.Where(b => !waiting.Contains(b.BookId)).OrderBy(b => b.BookId))
            (BookGenreRules.Check(book.NonFiction, book.Works, taxonomy).Count > 0 ? flagged : rest).Add(book.BookId);

        return [.. flagged, .. rest];
    }

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var book = await dispatcher.Query(new GetBookGenres(bookId), ct);
        if (book is null || book.Works.Count == 0) return [];

        var waiting = await dispatcher.Query(new GetBookIdsWithWaitingProposal(TidyProposalKind.AuthorGenreSpread), ct);
        if (waiting.Contains(bookId)) return [];

        var taxonomy = await GetTaxonomyAsync(ct);
        var issues = BookGenreRules.Check(book.NonFiction, book.Works, taxonomy);

        var currentNames = book.Works
            .SelectMany(w => w.GenreIds).Distinct()
            .Select(id => NameOf(id, taxonomy)).Order(StringComparer.Ordinal).ToList();

        var suggestion = await ai.SuggestBookGenresAsync(
            new BookGenresSuggestBook(
                book.Title, book.Subtitle, book.Author, currentNames,
                book.Synopsis, book.FirstPublishedYear, book.SeriesName, book.SeriesPosition),
            ct);

        var byName = taxonomy.Values.GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        var suggested = suggestion.SuggestedGenres
            .Where(name => byName.ContainsKey(name))
            .Select(name => byName[name])
            .Distinct().ToList();

        var proposed = Propose(book, suggested, taxonomy);
        var ruleOnly = Propose(book, [], taxonomy);
        var aiChangedTheSet = proposed.Zip(ruleOnly).Any(pair => !pair.First.GenreIds.SequenceEqual(pair.Second.GenreIds));

        var changed = proposed
            .Where(p => !p.GenreIds.SequenceEqual(book.Works.Single(w => w.WorkId == p.WorkId).GenreIds.Order()))
            .Select(p => new BookGenresWorkPayload(p.WorkId, p.GenreIds))
            .ToList();
        if (changed.Count == 0) return [];

        var proposedNames = proposed
            .SelectMany(w => w.GenreIds).Distinct()
            .Select(id => NameOf(id, taxonomy)).Order(StringComparer.Ordinal).ToList();

        return
        [
            new NewTidyProposal(
                TidyProposalKind.BookGenres,
                BookGenresSubject.Key(bookId),
                book.Title,
                currentNames.Count == 0 ? null : Display(currentNames, TidyProposal.ValueMaxLength),
                proposedNames.Count == 0 ? "No genres" : Display(proposedNames, TidyProposal.ValueMaxLength),
                BookGenresPayload.Serialize(changed),
                aiChangedTheSet ? Reason(issues, suggestion.Reasoning) : RuleReason(book, issues, taxonomy),
                issues.Count > 0 ? FlaggedConfidence : SampledConfidence),
        ];
    }

    private async Task<IReadOnlyDictionary<int, TaxonomyGenre>> GetTaxonomyAsync(CancellationToken ct) =>
        _taxonomy ??= BookGenreRules.Index(await dispatcher.Query(new GetTidyGenreTaxonomy(), ct));

    private static string NameOf(int id, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy) =>
        taxonomy.TryGetValue(id, out var genre) ? genre.Name : $"Genre {id}";

    private static string Display(IReadOnlyList<string> names, int max)
    {
        var text = string.Join(", ", names);
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }

    // The proposed genres per work: the AI's names (when any are in the
    // taxonomy) for the first work, the current genres for the rest, each
    // without a genre whose own ancestor it also carries.
    private static List<WorkGenres> Propose(
        BookGenreDetail book, IReadOnlyList<int> suggested, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy) =>
        book.Works
            .Select((work, index) =>
            {
                var ids = index == 0 && suggested.Count > 0 ? suggested : work.GenreIds.ToList();
                var redundant = BookGenreRules.RedundantAncestors(ids, taxonomy);
                return new WorkGenres(work.WorkId, ids.Except(redundant).Order().ToList());
            })
            .ToList();

    // The rules alone made the change, so the reason names what they removed
    // and why, in plain words, and carries no AI prose.
    private static string RuleReason(
        BookGenreDetail book, IReadOnlyList<BookGenreIssue> issues, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy)
    {
        var sentences = new List<string>();
        foreach (var work in book.Works)
            foreach (var ancestor in BookGenreRules.RedundantAncestors(work.GenreIds, taxonomy))
            {
                var descendant = work.GenreIds.Order().First(d => d != ancestor
                    && BookGenreRules.RedundantAncestors([d, ancestor], taxonomy).Contains(ancestor));
                var sentence = $"Removes {NameOf(ancestor, taxonomy)}: {NameOf(descendant, taxonomy)} is one of its sub-genres, so {NameOf(ancestor, taxonomy)} is implied.";
                if (!sentences.Contains(sentence)) sentences.Add(sentence);
            }

        var others = issues.Where(i => i.Kind != BookGenreIssueKind.AncestorAlongsideDescendant).ToList();
        if (others.Count > 0) sentences.Add(Found(others));
        return Collapse(string.Join(' ', sentences));
    }

    private static string Reason(IReadOnlyList<BookGenreIssue> issues, string? reasoning)
    {
        var text = issues.Count == 0 ? "" : Found(issues) + " ";
        text += string.IsNullOrWhiteSpace(reasoning) ? "Suggested by the AI." : reasoning.Trim();
        return Collapse(text);
    }

    private static string Found(IReadOnlyList<BookGenreIssue> issues)
    {
        var found = issues.Select(i => i.Kind).Distinct().Order().Select(kind => kind switch
        {
            BookGenreIssueKind.NoGenre => "no genre",
            BookGenreIssueKind.AncestorAlongsideDescendant => "a genre beside its own parent genre",
            _ => "a genre of the other category",
        });
        return $"Found {string.Join(", ", found)}.";
    }

    private static string Collapse(string text)
    {
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= TidyProposal.ReasonMaxLength ? text : text[..(TidyProposal.ReasonMaxLength - 1)] + "…";
    }
}
