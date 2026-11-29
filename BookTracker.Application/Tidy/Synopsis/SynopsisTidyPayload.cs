using System.Text.Json;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>
/// The payload of a <c>WorkSynopsisTidy</c> proposal: the work, its catalogue
/// synopsis as it was when the suggestion was made, and the tidied text, as
/// camelCase JSON in a fixed property order with no whitespace
/// (<c>workId</c>, <c>before</c>, <c>text</c>). The subject is the work
/// (<see cref="SynopsisLookupSubject"/>). The proposal's fingerprint hashes
/// the payload as written, so the same suggestion must always be written the
/// same way.
/// </summary>
public sealed record SynopsisTidyPayload(int WorkId, string Before, string Text)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(SynopsisTidyPayload payload) =>
        JsonSerializer.Serialize(payload with { Before = payload.Before.Trim(), Text = payload.Text.Trim() }, Options);

    /// <summary>Reads a payload, or null when it is not one or either text is
    /// blank.</summary>
    public static SynopsisTidyPayload? Parse(string json)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<SynopsisTidyPayload>(json, Options);
            return payload is null || string.IsNullOrWhiteSpace(payload.Before) || string.IsNullOrWhiteSpace(payload.Text)
                ? null : payload;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
