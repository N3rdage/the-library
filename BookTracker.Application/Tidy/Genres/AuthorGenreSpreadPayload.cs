using System.Text.Json;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>
/// The payload of an <c>AuthorGenreSpread</c> proposal: the genre to remove
/// from one work of one book, as camelCase JSON in a fixed property order with
/// no whitespace (<c>bookId</c>, <c>workId</c>, <c>genreId</c>). It holds
/// nothing that changes between runs, so a rejected removal has the same
/// fingerprint when it is found again.
/// </summary>
public sealed record AuthorGenreSpreadPayload(int BookId, int WorkId, int GenreId)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public string Serialize() => JsonSerializer.Serialize(this, Options);

    /// <summary>Reads a payload, or null when it is not one.</summary>
    public static AuthorGenreSpreadPayload? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<AuthorGenreSpreadPayload>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>The subject key of an <c>AuthorGenreSpread</c> proposal:
/// <c>book:{bookId}:work:{workId}:genre:{genreId}</c>.</summary>
public static class AuthorGenreSpreadSubject
{
    public static string Key(int bookId, int workId, int genreId) => $"book:{bookId}:work:{workId}:genre:{genreId}";

    public static bool TryParseBookId(string subjectKey, out int bookId)
    {
        bookId = 0;
        var parts = subjectKey.Split(':');
        return parts.Length == 6
            && parts[0] == "book" && parts[2] == "work" && parts[4] == "genre"
            && int.TryParse(parts[1], out bookId)
            && int.TryParse(parts[3], out _) && int.TryParse(parts[5], out _);
    }
}
