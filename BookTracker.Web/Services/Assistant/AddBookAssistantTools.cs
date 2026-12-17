using System.Text.Json;
using System.Text.Json.Nodes;
using BookTracker.Application;
using BookTracker.Application.Works;

namespace BookTracker.Web.Services.Assistant;

/// <summary>The assistant's fixed tool list, run on the server. Every tool reads;
/// none writes. A tool's answer goes back to the model as data.</summary>
internal sealed class AddBookAssistantTools(IBookLookupService lookup, IDispatcher dispatcher)
{
    public const string SearchCatalogues = "search_catalogues";
    public const string LookupIsbn = "lookup_isbn";
    public const string FindOwned = "find_owned";
    public const string ProposeFields = "propose_fields";

    // Enough for the model to pick a printing without flooding its context.
    private const int MaxSearchResults = 8;

    public static readonly IReadOnlyList<(string Name, string Description, string Schema)> Definitions =
    [
        (SearchCatalogues, "Search Open Library, Google Books and Trove for editions by title and/or author. Each result has an id to cite in propose_fields.",
            """{"type":"object","properties":{"title":{"type":"string"},"author":{"type":"string"}}}"""),
        (LookupIsbn, "Look up one ISBN in the catalogues. A found result has an id to cite in propose_fields.",
            """{"type":"object","properties":{"isbn":{"type":"string"}},"required":["isbn"]}"""),
        (FindOwned, "Check whether the library already owns this edition (by ISBN) or the work (by title and author).",
            """{"type":"object","properties":{"title":{"type":"string"},"author":{"type":"string"},"isbn":{"type":"string"}}}"""),
        (ProposeFields, "Propose values for Add book form fields. Every change needs a source: {kind:'photo',photo:n}, {kind:'catalogue',resultId:'...'}, {kind:'web',url:'...'} with the exact url of a web search result, or {kind:'asked'} for the user's own words.",
            """
            {"type":"object","required":["changes"],"properties":{"changes":{"type":"array","items":{"type":"object","required":["field","value","source"],
              "properties":{"field":{"type":"string","enum":["title","subtitle","authors","seriesName","seriesOrder","publisher","datePrinted","format","isbn","notes"]},
              "value":{"type":"string"},
              "source":{"type":"object","required":["kind"],"properties":{"kind":{"type":"string","enum":["photo","catalogue","web","asked"]},"photo":{"type":"integer"},"resultId":{"type":"string"},"url":{"type":"string"}}}}}}}}
            """),
    ];

    public Task<ToolOutcome> RunAsync(string name, JsonNode? input, AssistantTurnState state, CancellationToken ct) => name switch
    {
        SearchCatalogues => SearchAsync(input, state, ct),
        LookupIsbn => LookupIsbnAsync(input, state, ct),
        FindOwned => FindOwnedAsync(input, ct),
        ProposeFields => Task.FromResult(Propose(input, state)),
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
                format = r.Format?.ToString(),
                series = r.Series,
                seriesNumber = r.SeriesNumberRaw ?? r.SeriesNumber?.ToString(System.Globalization.CultureInfo.InvariantCulture),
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

    private static ToolOutcome Propose(JsonNode? input, AssistantTurnState state)
    {
        if ((input as JsonObject)?["changes"] is not JsonArray changes) return ToolOutcome.Error("Give a 'changes' array.");

        var accepted = new List<string>();
        var refused = new List<string>();
        foreach (var change in changes)
        {
            var field = Str(change, "field");
            var value = Str(change, "value");
            var source = (change as JsonObject)?["source"] as JsonObject;
            var why = Refusal(field, value, source, state);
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
        return refused.Count == 0
            ? new ToolOutcome(summary, false)
            : ToolOutcome.Error($"Refused: {string.Join("; ", refused)}. {summary}");
    }

    private static string? Refusal(string? field, string? value, JsonNode? source, AssistantTurnState state)
    {
        if (field is null || !AddBookDraft.FieldNames.Contains(field)) return "unknown field";
        if (value is null) return "no value";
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

    private static string? Str(JsonNode? node, string name) =>
        node is JsonObject o && o[name] is JsonValue v && !string.IsNullOrWhiteSpace(v.ToString()) ? v.ToString().Trim() : null;

    private static int? Int(JsonNode? node, string name) =>
        node is JsonObject o && o[name] is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

    private static string CleanIsbn(string? isbn) =>
        new string((isbn ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
}

internal sealed record ToolOutcome(string Content, bool IsError)
{
    public static ToolOutcome Ok(object data) => new(JsonSerializer.Serialize(data, JsonSerializerOptions.Web), false);
    public static ToolOutcome Error(string message) => new(message, true);
}

/// <summary>What one turn's tools share: the photo count, the catalogue result
/// ids cited and web search result URLs returned so far in the conversation, and
/// the changes accepted this turn.</summary>
internal sealed class AssistantTurnState(int photoCount, IEnumerable<string> citedIds, IEnumerable<string> webResultUrls)
{
    private readonly List<string> _cited = [.. citedIds];
    private readonly List<string> _webUrls = [.. webResultUrls];
    private readonly List<ProposedFieldChange> _accepted = [];

    public int PhotoCount => photoCount;
    public IReadOnlyList<string> CitedIds => _cited;
    public IReadOnlyList<string> WebResultUrls => _webUrls;
    public IReadOnlyList<ProposedFieldChange> Accepted => _accepted;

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
