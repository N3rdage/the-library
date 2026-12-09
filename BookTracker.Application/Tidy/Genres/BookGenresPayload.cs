using System.Text.Json;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>The proposed genres of one work.</summary>
public sealed record BookGenresWorkPayload(int WorkId, IReadOnlyList<int> GenreIds);

/// <summary>
/// The payload of a <c>BookGenres</c> proposal: the works that change, by work
/// id, each with its genre ids ascending, as camelCase JSON in a fixed property
/// order with no whitespace (<c>works</c>, then per work <c>workId</c> and
/// <c>genreIds</c>). The proposal's fingerprint hashes the payload as written,
/// so the same suggestion must always be written the same way.
/// </summary>
public sealed record BookGenresPayload(IReadOnlyList<BookGenresWorkPayload> Works)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(IEnumerable<BookGenresWorkPayload> works) =>
        JsonSerializer.Serialize(
            new BookGenresPayload(works
                .OrderBy(w => w.WorkId)
                .Select(w => new BookGenresWorkPayload(w.WorkId, w.GenreIds.Distinct().Order().ToList()))
                .ToList()),
            Options);

    /// <summary>Reads a payload, or null when it is not one.</summary>
    public static BookGenresPayload? Parse(string json)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<BookGenresPayload>(json, Options);
            return payload?.Works is null || payload.Works.Any(w => w?.GenreIds is null) ? null : payload;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>The subject key of a <c>BookGenres</c> proposal:
/// <c>book:{id}</c>.</summary>
public static class BookGenresSubject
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
