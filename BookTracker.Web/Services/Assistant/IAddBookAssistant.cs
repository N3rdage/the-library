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
    AddBookAssistantTranscript? Transcript,
    AddBookWaiting? Waiting = null);

/// <summary>What the person sees under "Waiting for you": the field values the
/// assistant proposed that they have neither used nor dismissed, and whether a
/// cover, a crop or a set offer is still open.</summary>
public sealed record AddBookWaiting(
    IReadOnlyList<WaitingField>? Fields = null, bool Cover = false, bool Crop = false, bool Set = false);

/// <summary>One waiting field value, named as <see cref="AddBookDraft"/> names fields.</summary>
public sealed record WaitingField(string Field, string Value);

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
    string? Notes = null,
    string? Category = null,
    IReadOnlyList<string>? Genres = null,
    string? EditionNumber = null,
    string? FirstPublished = null)
{
    public static readonly IReadOnlySet<string> FieldNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "title", "subtitle", "authors", "seriesName", "seriesOrder", "publisher", "datePrinted", "format", "isbn", "notes", "category", "genres", "editionNumber", "firstPublished",
    };
}

public sealed record AddBookAssistantReply(
    string Reply,
    IReadOnlyList<ProposedFieldChange> Changes,
    AddBookAssistantTranscript Transcript,
    ProposedCover? Cover = null,
    ProposedCrop? Crop = null,
    ProposedSet? Set = null);

/// <summary>A cover image to use, offered only once the server has downloaded it
/// under the cover mirror's rules. <see cref="Url"/> is a cover URL a catalogue
/// tool returned (<c>catalogue</c>) or a web search result URL (<c>web</c>).</summary>
public sealed record ProposedCover(string Url, FieldSource Source);

/// <summary>A crop of one of this turn's photos (1-based <see cref="Photo"/>) to
/// stand as the cover: the box is fractions of the photo as displayed (EXIF
/// orientation applied), and <see cref="QuarterTurns"/> clockwise quarter turns
/// (0 to 3) are applied after the crop.</summary>
public sealed record ProposedCrop(int Photo, double X, double Y, double W, double H, int QuarterTurns);

/// <summary>A run of volumes of one series to open in Add a set, with the source it
/// rests on. Nothing is saved until the person saves in the form.</summary>
public sealed record ProposedSet(string SeriesName, int First, int Last, FieldSource Source);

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
/// images, and never the provider's web search blocks, which live only within the
/// turn that ran them), the ids of every catalogue result returned, the URLs of
/// every web search result returned and the cover URLs catalogue results carried,
/// so a later turn can check what a proposal cites and tell the model which
/// earlier URLs it can still cite.</summary>
public sealed record AddBookAssistantTranscript(
    IReadOnlyList<TranscriptMessage> Messages,
    IReadOnlyList<string> CatalogueResultIds,
    IReadOnlyList<string>? WebResultUrls = null,
    IReadOnlyList<string>? CoverUrls = null);

public sealed record TranscriptMessage(string Role, IReadOnlyList<TranscriptBlock> Blocks)
{
    public const string UserRole = "user";
    public const string AssistantRole = "assistant";
}

/// <summary><see cref="Kind"/> is <c>text</c>, <c>photos</c> (the <c>[photo n]</c>
/// markers standing where the images went), <c>tool_use</c> (<see cref="Json"/>
/// holds the input) or <c>tool_result</c>. Blocks the provider runs itself (its
/// web search calls and results) are never transcript blocks.</summary>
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
}
