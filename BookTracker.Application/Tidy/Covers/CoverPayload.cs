using System.Text.Json;

namespace BookTracker.Application.Tidy.Covers;

/// <summary>
/// The payload of a <c>Cover</c> proposal: the edition and the cover URL to
/// give it, as camelCase JSON in a fixed property order with no whitespace
/// (<c>editionId</c>, <c>url</c>). A null <c>url</c> is a "needs a photo"
/// proposal, which accepting records and changes nothing. The proposal's
/// fingerprint hashes the payload as written, so the same suggestion must
/// always be written the same way.
/// </summary>
public sealed record CoverPayload(int EditionId, string? Url)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(CoverPayload payload) =>
        JsonSerializer.Serialize(
            new CoverPayload(payload.EditionId, string.IsNullOrWhiteSpace(payload.Url) ? null : payload.Url.Trim()),
            Options);

    /// <summary>Reads a payload, or null when it is not one.</summary>
    public static CoverPayload? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<CoverPayload>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>The subject key of a <c>Cover</c> proposal: the edition, so each
/// flagged edition of a book is its own waiting proposal.</summary>
public static class CoverSubject
{
    private const string Prefix = "edition:";

    public static string Key(int editionId) => $"{Prefix}{editionId}";

    public static bool TryParseEditionId(string subjectKey, out int editionId)
    {
        editionId = 0;
        return subjectKey.StartsWith(Prefix, StringComparison.Ordinal)
            && int.TryParse(subjectKey.AsSpan(Prefix.Length), out editionId);
    }
}
