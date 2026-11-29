using System.Text.Json;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>
/// The payload of a <c>BookSynopsisSuggest</c> proposal: the book, the
/// suggested text, and what the text rests on, as camelCase JSON in a fixed
/// property order with no whitespace (<c>bookId</c>, <c>text</c>,
/// <c>basis</c>). The basis is always
/// <see cref="SynopsisSuggestPayload.ModelKnowledge"/>: the model wrote from its
/// own knowledge alone. The subject is the book
/// (<see cref="BookSynopsisSubject"/>). The proposal's fingerprint hashes the
/// payload as written, so the same suggestion must always be written the same
/// way.
/// </summary>
public sealed record BookSynopsisSuggestPayload(int BookId, string Text, string Basis = SynopsisSuggestPayload.ModelKnowledge)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(BookSynopsisSuggestPayload payload) =>
        JsonSerializer.Serialize(payload with { Text = payload.Text.Trim() }, Options);

    /// <summary>Reads a payload, or null when it is not one, its text is blank,
    /// or its basis is not <see cref="SynopsisSuggestPayload.ModelKnowledge"/>.</summary>
    public static BookSynopsisSuggestPayload? Parse(string json)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<BookSynopsisSuggestPayload>(json, Options);
            return payload is null || string.IsNullOrWhiteSpace(payload.Text)
                || payload.Basis != SynopsisSuggestPayload.ModelKnowledge
                ? null : payload;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>The subject key of a <c>BookSynopsisSuggest</c> proposal:
/// <c>book:{id}</c>.</summary>
public static class BookSynopsisSubject
{
    private const string Prefix = "book:";

    public static string Key(int bookId) => $"{Prefix}{bookId}";

    public static bool TryParseBookId(string subjectKey, out int bookId)
    {
        bookId = 0;
        return subjectKey.StartsWith(Prefix, StringComparison.Ordinal)
            && int.TryParse(subjectKey.AsSpan(Prefix.Length), out bookId);
    }
}
