namespace BookTracker.Web.Services.Assistant;

/// <summary>Runs one turn of the Add book assistant: the model may search the
/// catalogues and the library, and proposes field changes for the user to take.
/// It never saves; nothing it does writes to the catalogue.</summary>
public interface IAddBookAssistant
{
    Task<AddBookAssistantReply> RunTurnAsync(AddBookAssistantTurn turn, CancellationToken ct = default);
}

/// <summary>One turn's input. <see cref="Photos"/> are base64 JPEGs (at most
/// four), re-sent every turn because the transcript never holds them.</summary>
public sealed record AddBookAssistantTurn(
    string Message,
    IReadOnlyList<string> Photos,
    AddBookDraft Draft,
    AddBookAssistantTranscript? Transcript);

/// <summary>The Add book form's fields as they stand, named as the Vue form
/// (<c>addBookRules.ts</c>) names them.</summary>
public sealed record AddBookDraft(
    string? Title = null,
    string? Subtitle = null,
    IReadOnlyList<string>? Authors = null,
    string? SeriesName = null,
    string? SeriesOrder = null,
    string? Publisher = null,
    string? DatePrinted = null,
    string? Format = null,
    string? Isbn = null,
    string? Notes = null)
{
    public static readonly IReadOnlySet<string> FieldNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "title", "subtitle", "authors", "seriesName", "seriesOrder", "publisher", "datePrinted", "format", "isbn", "notes",
    };
}

public sealed record AddBookAssistantReply(
    string Reply,
    IReadOnlyList<ProposedFieldChange> Changes,
    AddBookAssistantTranscript Transcript);

/// <summary>A proposed value and where it came from: <c>photo</c> (with
/// <see cref="FieldSource.Photo"/>, 1-based), <c>catalogue</c> (with the
/// <see cref="FieldSource.ResultId"/> a catalogue tool returned), <c>web</c> (with
/// the <see cref="FieldSource.Url"/> of a web search result returned in the
/// conversation) or <c>asked</c> (the user's own words).</summary>
public sealed record ProposedFieldChange(string Field, string Value, FieldSource Source);

public sealed record FieldSource(string Kind, int? Photo = null, string? ResultId = null, string? Url = null)
{
    public const string PhotoKind = "photo";
    public const string CatalogueKind = "catalogue";
    public const string WebKind = "web";
    public const string AskedKind = "asked";
}

/// <summary>The conversation so far: text, tool calls and tool results only (never
/// images), the ids of every catalogue result returned and the URLs of every web
/// search result returned, so a later turn can check what a proposal cites.</summary>
public sealed record AddBookAssistantTranscript(
    IReadOnlyList<TranscriptMessage> Messages,
    IReadOnlyList<string> CatalogueResultIds,
    IReadOnlyList<string>? WebResultUrls = null);

public sealed record TranscriptMessage(string Role, IReadOnlyList<TranscriptBlock> Blocks)
{
    public const string UserRole = "user";
    public const string AssistantRole = "assistant";
}

/// <summary><see cref="Kind"/> is <c>text</c>, <c>photos</c> (the <c>[photo n]</c>
/// markers standing where the images went), <c>tool_use</c> (<see cref="Json"/>
/// holds the input), <c>tool_result</c>, or a block the provider ran itself,
/// <c>server_tool_use</c> or <c>web_search_tool_result</c>, kept whole as the
/// provider's JSON in <see cref="Json"/> so it can be sent back unchanged.</summary>
public sealed record TranscriptBlock(
    string Kind,
    string? Text = null,
    string? ToolUseId = null,
    string? ToolName = null,
    string? Json = null,
    bool IsError = false)
{
    public const string TextKind = "text";
    public const string PhotosKind = "photos";
    public const string ToolUseKind = "tool_use";
    public const string ToolResultKind = "tool_result";
    public const string ServerToolUseKind = "server_tool_use";
    public const string WebSearchResultKind = "web_search_tool_result";
}
