using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BookTracker.Application;
using BookTracker.Application.Formatting;
using BookTracker.Application.Genres;
using BookTracker.Application.Series;
using BookTracker.Application.Works;
using BookTracker.Web.Services.Covers;

namespace BookTracker.Web.Services.Assistant;

/// <summary>The assistant's fixed tool list, run on the server. Every tool reads;
/// none writes. A tool's answer goes back to the model as data.</summary>
internal sealed partial class AddBookAssistantTools(IBookLookupService lookup, IDispatcher dispatcher, ICoverImageDownloader downloader)
{
    public const string SearchCatalogues = "search_catalogues";
    public const string LookupIsbn = "lookup_isbn";
    public const string FindOwned = "find_owned";
    public const string ProposeFields = "propose_fields";
    public const string ProposeCover = "propose_cover";
    public const string ProposeCrop = "propose_crop";
    public const string ProposeSet = "propose_set";

    private const int MaxSeriesNameLength = 200;

    // Enough for the model to pick a printing without flooding its context.
    private const int MaxSearchResults = 8;

    // The smallest box side, as the crop dialog allows (minFraction in cropBox.ts).
    internal const double MinCropFraction = 0.1;

    // Fractions that sum to the edge (0.7 + 0.3) can land a hair past 1 in doubles.
    private const double EdgeTolerance = 1e-9;

    public static readonly IReadOnlyList<(string Name, string Description, string Schema)> Definitions =
    [
        (SearchCatalogues, "Search Open Library, Google Books and Trove for editions by title and/or author. Each result has an id to cite in propose_fields, and may have a coverUrl to offer with propose_cover.",
            """{"type":"object","properties":{"title":{"type":"string"},"author":{"type":"string"}}}"""),
        (LookupIsbn, "Look up one ISBN in the catalogues. A found result has an id to cite in propose_fields.",
            """{"type":"object","properties":{"isbn":{"type":"string"}},"required":["isbn"]}"""),
        (FindOwned, "Check whether the library already owns this edition (by ISBN) or the work (by title and author).",
            """{"type":"object","properties":{"title":{"type":"string"},"author":{"type":"string"},"isbn":{"type":"string"}}}"""),
        (ProposeFields, "Propose values for Add book form fields. Every change needs a source: {kind:'photo',photo:n}, {kind:'catalogue',resultId:'...'}, {kind:'web',url:'...'} with the exact url of a web search result, or {kind:'asked'} for the user's own words. format is one of Hardcover, Trade Paperback, Mass Market Paperback, Large Print. category is Fiction or Non-fiction: \"This is an atlas\" read from the title page is a fair source for Non-fiction and a Reference genre; a guess from the author's name is not. genres is names from the library's genre list given in the conversation, separated by \"; \": never invent one, a name not on the list is dropped, and a parent genre is dropped when one of its sub-genres is proposed too. editionNumber is a whole number from 1 to 99 as the copyright page gives it (\"Second edition\" is 2). firstPublished is when the work was first published: 1973, 1973-10, 1973-10-12 or \"12 October 1973\". Nothing is set: each value waits under \"Waiting for you\" until the person uses it.",
            """
            {"type":"object","required":["changes"],"properties":{"changes":{"type":"array","items":{"type":"object","required":["field","value","source"],
              "properties":{"field":{"type":"string","enum":["title","subtitle","authors","seriesName","seriesOrder","publisher","datePrinted","format","isbn","notes","category","genres","editionNumber","firstPublished"]},
              "value":{"type":"string"},
              "source":{"type":"object","required":["kind"],"properties":{"kind":{"type":"string","enum":["photo","catalogue","web","asked"]},"photo":{"type":"integer"},"resultId":{"type":"string"},"url":{"type":"string"}}}}}}}}
            """),
        (ProposeCover, "Offer a cover image: the exact coverUrl of a catalogue result, or the exact url of a web search result that is an image. The server downloads it first and refuses what it cannot use.",
            """{"type":"object","required":["url"],"properties":{"url":{"type":"string"}}}"""),
        (ProposeCrop, "Offer a crop of one of the person's photos to stand as the cover: box is fractions {x,y,w,h} of the photo as shown, w and h at least 0.1; quarterTurns (0-3) turns the crop clockwise.",
            """
            {"type":"object","required":["photo","box"],"properties":{"photo":{"type":"integer"},
              "box":{"type":"object","required":["x","y","w","h"],"properties":{"x":{"type":"number"},"y":{"type":"number"},"w":{"type":"number"},"h":{"type":"number"}}},
              "quarterTurns":{"type":"integer","enum":[0,1,2,3]}}}
            """),
        (ProposeSet, "Offer to open Add a set for several volumes of one series: seriesName, first and last volume number (at most 500 volumes). It needs a source like propose_fields: {kind:'photo',photo:n}, {kind:'catalogue',resultId:'...'}, {kind:'web',url:'...'} or {kind:'asked'}. Nothing is saved; the person reviews the form.",
            """
            {"type":"object","required":["seriesName","first","last","source"],"properties":{"seriesName":{"type":"string"},"first":{"type":"integer"},"last":{"type":"integer"},
              "source":{"type":"object","required":["kind"],"properties":{"kind":{"type":"string","enum":["photo","catalogue","web","asked"]},"photo":{"type":"integer"},"resultId":{"type":"string"},"url":{"type":"string"}}}}}
            """),
    ];

    public Task<ToolOutcome> RunAsync(string name, JsonNode? input, AssistantTurnState state, CancellationToken ct) => name switch
    {
        SearchCatalogues => SearchAsync(input, state, ct),
        LookupIsbn => LookupIsbnAsync(input, state, ct),
        FindOwned => FindOwnedAsync(input, ct),
        ProposeFields => ProposeAsync(input, state, ct),
        ProposeCover => ProposeCoverAsync(input, state, ct),
        ProposeCrop => Task.FromResult(ProposeCropOf(input, state)),
        ProposeSet => Task.FromResult(ProposeSetOf(input, state)),
        _ => Task.FromResult(ToolOutcome.Error($"Unknown tool '{name}'; nothing ran.")),
    };

    private async Task<ToolOutcome> SearchAsync(JsonNode? input, AssistantTurnState state, CancellationToken ct)
    {
        var title = Str(input, "title");
        var author = Str(input, "author");
        if (title is null && author is null) return ToolOutcome.Error("Give a title, an author or both.");

        var found = await lookup.SearchEditionsAsync(title, author, null, ct);
        var results = found.Candidates.Take(MaxSearchResults).Select(c => new
        {
            id = state.Cite(),
            source = c.Source,
            title = c.Title,
            subtitle = c.Subtitle,
            author = c.Author,
            publishers = c.Publishers,
            year = c.EarliestEditionYear ?? c.FirstPublishYear,
            format = c.Format,
            edition = c.EditionStatement,
            isbn = c.Isbn,
            coverUrl = state.SawCover(c.CoverUrl),
        }).ToList();
        return ToolOutcome.Ok(new { results, failedCatalogues = found.FailedCatalogues });
    }

    private async Task<ToolOutcome> LookupIsbnAsync(JsonNode? input, AssistantTurnState state, CancellationToken ct)
    {
        var isbn = CleanIsbn(Str(input, "isbn"));
        if (isbn.Length is not (10 or 13)) return ToolOutcome.Error("An ISBN has 10 or 13 characters once spaces and hyphens are removed.");

        var r = await lookup.LookupByIsbnAsync(isbn, ct);
        if (r is null) return ToolOutcome.Ok(new { found = false });
        return ToolOutcome.Ok(new
        {
            found = true,
            result = new
            {
                id = state.Cite(),
                source = r.Source,
                isbn = r.Isbn,
                title = r.Title,
                subtitle = r.Subtitle,
                author = r.Author,
                publisher = r.Publisher,
                datePrinted = r.DatePrinted,
                format = r.Format?.DisplayName(),
                series = r.Series,
                seriesNumber = r.SeriesNumberRaw ?? r.SeriesNumber?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                coverUrl = state.SawCover(r.CoverUrl),
            },
        });
    }

    private async Task<ToolOutcome> FindOwnedAsync(JsonNode? input, CancellationToken ct)
    {
        var title = Str(input, "title");
        var isbn = CleanIsbn(Str(input, "isbn"));
        if (title is null && isbn.Length == 0) return ToolOutcome.Error("Give an ISBN, a title or both.");

        var owned = await dispatcher.Query(new FindOwnedWork(isbn, title, Str(input, "author")), ct);
        return owned is null
            ? ToolOutcome.Ok(new { owned = false })
            : ToolOutcome.Ok(new { owned = true, bookId = owned.BookId, title = owned.BookTitle, sameEdition = owned.SameEdition });
    }

    private async Task<ToolOutcome> ProposeAsync(JsonNode? input, AssistantTurnState state, CancellationToken ct)
    {
        if ((input as JsonObject)?["changes"] is not JsonArray changes) return ToolOutcome.Error("Give a 'changes' array.");

        var accepted = new List<string>();
        var refused = new List<string>();
        var notes = new List<string>();
        IReadOnlyList<GenrePickerOption>? library = null;
        foreach (var change in changes)
        {
            var field = Str(change, "field");
            var value = Str(change, "value");
            var source = (change as JsonObject)?["source"] as JsonObject;
            var why = Refusal(field, value, source, state);
            if (why is null && field == "format")
            {
                if (AssistantFormats.TryFromDisplay(value!, out var enumName)) value = enumName;
                else why = $"format must be one of {AssistantFormats.Accepted}";
            }
            if (why is null && field == "category")
            {
                if (AssistantCategories.TryFromDisplay(value!, out var categoryName)) value = categoryName;
                else why = $"category must be one of {AssistantCategories.Accepted}";
            }
            if (why is null && field == "genres")
            {
                library ??= await dispatcher.Query(new GetGenreOptions(), ct);
                var resolved = AssistantGenres.Resolve(value!, library);
                if (resolved.Unknown.Count > 0)
                    notes.Add($"not in the library's genre list, so dropped: {string.Join(", ", resolved.Unknown)}");
                if (resolved.ImpliedByChild.Count > 0)
                    notes.Add($"dropped because a sub-genre of each is also proposed: {string.Join(", ", resolved.ImpliedByChild)}");
                if (resolved.Kept.Count == 0) why = "none of the names is in the library's genre list";
                else value = resolved.Value;
            }
            if (why is null && field == "editionNumber" && !EditionNumberShape().IsMatch(value!))
                why = "editionNumber must be a whole number from 1 to 99";
            if (why is null && field == "firstPublished" && PartialDateParser.TryParse(value) is null)
                why = "firstPublished must be a date like 1973, 1973-10, 1973-10-12 or 12 October 1973";
            if (why is not null)
            {
                refused.Add($"{field ?? "(no field)"}: {why}");
                continue;
            }
            state.Accept(new ProposedFieldChange(field!, value!,
                new FieldSource(Str(source, "kind")!, Int(source, "photo"), Str(source, "resultId"), Str(source, "url"))));
            accepted.Add(field!);
        }

        var summary = $"Accepted: {(accepted.Count == 0 ? "none" : string.Join(", ", accepted))}.";
        if (notes.Count > 0) summary += $" Genres {string.Join("; ", notes)}.";
        return refused.Count == 0
            ? new ToolOutcome(summary, false)
            : ToolOutcome.Error($"Refused: {string.Join("; ", refused)}. {summary}");
    }

    // The Add book form's own rule (editionNumberShape in addBookRules.ts).
    [GeneratedRegex(@"^[1-9]\d?$")]
    private static partial Regex EditionNumberShape();

    private static string? Refusal(string? field, string? value, JsonNode? source, AssistantTurnState state)
    {
        if (field is null || !AddBookDraft.FieldNames.Contains(field)) return "unknown field";
        if (value is null) return "no value";
        return SourceRefusal(source, state);
    }

    private static string? SourceRefusal(JsonNode? source, AssistantTurnState state)
    {
        if (source is null) return "no source; propose only what a photo shows, a catalogue or web search result says or the user said";
        switch (Str(source, "kind"))
        {
            case FieldSource.PhotoKind:
                var photo = Int(source, "photo") ?? 0;
                return photo >= 1 && photo <= state.PhotoCount
                    ? null
                    : $"photo {photo} is not one of the {state.PhotoCount} photos this turn";
            case FieldSource.CatalogueKind:
                var id = Str(source, "resultId");
                return id is not null && state.IsCited(id)
                    ? null
                    : $"result '{id}' was not returned by a catalogue tool in this conversation";
            case FieldSource.WebKind:
                var url = Str(source, "url");
                return url is not null && state.WebResultUrls.Contains(url)
                    ? null
                    : $"url '{url}' was not returned by a web search in this conversation";
            case FieldSource.AskedKind:
                return null;
            default:
                return "the source kind must be photo, catalogue, web or asked";
        }
    }

    // Three checks, all of which must pass: the conversation returned the URL, the
    // mirror's URL policy allows it, and it downloads as an allowed image (the
    // downloader holds the address, redirect, type and size rules).
    private async Task<ToolOutcome> ProposeCoverAsync(JsonNode? input, AssistantTurnState state, CancellationToken ct)
    {
        var url = Str(input, "url");
        if (url is null) return ToolOutcome.Error("Give the 'url' of the cover.");
        var kind = state.CoverUrls.Contains(url) ? FieldSource.CatalogueKind
            : state.WebResultUrls.Contains(url) ? FieldSource.WebKind
            : null;
        if (kind is null)
            return ToolOutcome.Error($"Refused: url '{url}' was not returned as a catalogue coverUrl or a web search result in this conversation.");
        if (CoverFetchPolicy.Validate(url) is { } why)
            return ToolOutcome.Error($"Refused: the cover cannot be fetched ({why}).");
        if (await downloader.DownloadAsync(url, ct) is null)
            return ToolOutcome.Error("Refused: the cover did not download as a JPEG, PNG, GIF or WebP image of at most 10 MiB from a public address.");

        state.Offer(new ProposedCover(url, new FieldSource(kind, Url: url)));
        return new ToolOutcome("Accepted: the cover is offered to the person.", false);
    }

    private static ToolOutcome ProposeCropOf(JsonNode? input, AssistantTurnState state)
    {
        var photo = Int(input, "photo") ?? 0;
        if (photo < 1 || photo > state.PhotoCount)
            return ToolOutcome.Error($"Refused: photo {photo} is not one of the {state.PhotoCount} photos this turn.");

        var box = (input as JsonObject)?["box"];
        double?[] sides = [Dbl(box, "x"), Dbl(box, "y"), Dbl(box, "w"), Dbl(box, "h")];
        if (sides.Any(s => s is not (>= 0.0 and <= 1.0)))
            return ToolOutcome.Error("Refused: box needs x, y, w and h, each a fraction from 0 to 1.");
        var (x, y, w, h) = (sides[0]!.Value, sides[1]!.Value, sides[2]!.Value, sides[3]!.Value);
        if (w < MinCropFraction || h < MinCropFraction)
            return ToolOutcome.Error($"Refused: w and h must each be at least {MinCropFraction}.");
        if (x + w > 1 + EdgeTolerance || y + h > 1 + EdgeTolerance)
            return ToolOutcome.Error("Refused: the box must lie within the photo (x + w and y + h at most 1).");

        var turns = (input as JsonObject)?["quarterTurns"] is null ? 0 : Int(input, "quarterTurns");
        if (turns is not (>= 0 and <= 3))
            return ToolOutcome.Error("Refused: quarterTurns must be a whole number from 0 to 3.");

        state.Offer(new ProposedCrop(photo, x, y, w, h, turns.Value));
        return new ToolOutcome("Accepted: the crop is offered to the person.", false);
    }

    private static ToolOutcome ProposeSetOf(JsonNode? input, AssistantTurnState state)
    {
        var name = Str(input, "seriesName");
        if (name is null) return ToolOutcome.Error("Refused: give the 'seriesName'.");
        if (name.Length > MaxSeriesNameLength)
            return ToolOutcome.Error($"Refused: seriesName is at most {MaxSeriesNameLength} characters.");
        var first = Int(input, "first");
        var last = Int(input, "last");
        if (first is null or < 1 || last is null || last < first)
            return ToolOutcome.Error("Refused: first and last must be whole numbers with 1 <= first <= last.");
        if (last.Value - first.Value + 1 > VolumeRange.MaxVolumes)
            return ToolOutcome.Error($"Refused: a set holds at most {VolumeRange.MaxVolumes} volumes.");

        var source = (input as JsonObject)?["source"] as JsonObject;
        if (SourceRefusal(source, state) is { } why) return ToolOutcome.Error($"Refused: {why}.");

        state.Offer(new ProposedSet(name, first.Value, last.Value,
            new FieldSource(Str(source, "kind")!, Int(source, "photo"), Str(source, "resultId"), Str(source, "url"))));
        return new ToolOutcome("Accepted: the set is offered to the person.", false);
    }

    private static string? Str(JsonNode? node, string name) =>
        node is JsonObject o && o[name] is JsonValue v && !string.IsNullOrWhiteSpace(v.ToString()) ? v.ToString().Trim() : null;

    private static int? Int(JsonNode? node, string name) =>
        node is JsonObject o && o[name] is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

    private static double? Dbl(JsonNode? node, string name) =>
        node is JsonObject o && o[name] is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    private static string CleanIsbn(string? isbn) =>
        new string((isbn ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
}

internal sealed record ToolOutcome(string Content, bool IsError)
{
    public static ToolOutcome Ok(object data) => new(JsonSerializer.Serialize(data, JsonSerializerOptions.Web), false);
    public static ToolOutcome Error(string message) => new(message, true);
}

/// <summary>What one turn's tools share: the photo count, the catalogue result
/// ids cited, web search result URLs and catalogue cover URLs returned so far in
/// the conversation, and the changes, cover and crop accepted this turn.</summary>
internal sealed class AssistantTurnState(
    int photoCount, IEnumerable<string> citedIds, IEnumerable<string> webResultUrls, IEnumerable<string> coverUrls)
{
    private readonly List<string> _cited = [.. citedIds];
    private readonly List<string> _webUrls = [.. webResultUrls];
    private readonly List<string> _coverUrls = [.. coverUrls];
    private readonly List<ProposedFieldChange> _accepted = [];

    public int PhotoCount => photoCount;
    public IReadOnlyList<string> CitedIds => _cited;
    public IReadOnlyList<string> WebResultUrls => _webUrls;
    public IReadOnlyList<string> CoverUrls => _coverUrls;
    public IReadOnlyList<ProposedFieldChange> Accepted => _accepted;

    // A later offer in the turn replaces the earlier one.
    public ProposedCover? Cover { get; private set; }
    public ProposedCrop? Crop { get; private set; }
    public ProposedSet? Set { get; private set; }

    public void Offer(ProposedCover cover) => Cover = cover;
    public void Offer(ProposedCrop crop) => Crop = crop;
    public void Offer(ProposedSet set) => Set = set;

    // Records a catalogue result's cover URL as citable and hands it back for the result.
    public string? SawCover(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        if (!_coverUrls.Contains(url)) _coverUrls.Add(url);
        return url;
    }

    // Ids count up across the whole conversation, so one id never names two results.
    public string Cite()
    {
        var id = $"r{_cited.Count + 1}";
        _cited.Add(id);
        return id;
    }

    public bool IsCited(string id) => _cited.Contains(id);

    public void SawWebResult(string url)
    {
        if (!_webUrls.Contains(url)) _webUrls.Add(url);
    }

    // A later proposal for the same field replaces the earlier one.
    public void Accept(ProposedFieldChange change)
    {
        _accepted.RemoveAll(c => c.Field == change.Field);
        _accepted.Add(change);
    }
}
