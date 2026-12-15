using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BookTracker.Application.Duplicates;

namespace BookTracker.Application.Tidy.Works;

/// <summary>
/// The payload of a <c>MissingWorks</c> proposal: the one work to add to the
/// book, as camelCase JSON in a fixed property order with no whitespace
/// (<c>title</c>, <c>authors</c>, <c>year</c>). A correction of a misspelt
/// title on the book adds <c>correctsWorkId</c> and <c>correctsTitle</c> (the
/// work and the title it had when proposed), written only when set, so an add
/// is written exactly as it always is. An add that the examining pass judged
/// to be a different work from a near title on the book (that work is matched
/// exactly by another entry, or corrected by an earlier one) carries
/// <c>distinctFromNear: true</c>, again only when set, so the applier's
/// near-title refusal does not apply to it. The proposal's fingerprint hashes the
/// payload as written, so the same suggestion must always be written the same
/// way.
/// </summary>
public sealed record MissingWorkPayload(
    string Title,
    IReadOnlyList<string> Authors,
    int? Year,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? CorrectsWorkId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CorrectsTitle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? DistinctFromNear = null)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(MissingWorkPayload payload) =>
        JsonSerializer.Serialize(
            new MissingWorkPayload(
                payload.Title.Trim(),
                payload.Authors.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct().ToList(),
                payload.Year,
                payload.CorrectsWorkId,
                payload.CorrectsTitle?.Trim(),
                payload.DistinctFromNear == true ? true : null),
            Options);

    /// <summary>Reads a payload, or null when it is not one or names no title.</summary>
    public static MissingWorkPayload? Parse(string json)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<MissingWorkPayload>(json, Options);
            return payload is null || string.IsNullOrWhiteSpace(payload.Title) || payload.Authors is null ? null : payload;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>The subject key of a <c>MissingWorks</c> proposal: the book and,
/// by a hash of its normalised title, the one work to add, so each entry of a
/// book's contents is its own waiting proposal.</summary>
public static class MissingWorksSubject
{
    private const string Prefix = "book:";

    public static string Key(int bookId, string workTitle)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(NormalizeTitle(workTitle)));
        return $"{Prefix}{bookId}:work:{Convert.ToHexString(hash)[..16].ToLowerInvariant()}";
    }

    public static bool TryParseBookId(string subjectKey, out int bookId)
    {
        bookId = 0;
        if (!subjectKey.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var rest = subjectKey.AsSpan(Prefix.Length);
        var colon = rest.IndexOf(':');
        return int.TryParse(colon < 0 ? rest : rest[..colon], out bookId);
    }

    /// <summary>A title as the library compares titles: case, punctuation,
    /// spacing and a leading article ignored.</summary>
    public static string NormalizeTitle(string? title) => DuplicateNormalization.Title(title);
}
