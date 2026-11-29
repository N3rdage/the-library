using System.Text.Json;
using System.Text.Json.Serialization;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>
/// The payload of a <c>WorkSynopsisLookup</c> proposal: the work, the full
/// catalogue text and its provider, as camelCase JSON in a fixed property
/// order with no whitespace (<c>workId</c>, <c>text</c>, <c>source</c>, the
/// source by name). The proposal's fingerprint hashes the payload as written,
/// so the same suggestion must always be written the same way.
/// </summary>
public sealed record SynopsisLookupPayload(int WorkId, string Text, SynopsisSource Source)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(SynopsisLookupPayload payload) =>
        JsonSerializer.Serialize(payload with { Text = payload.Text.Trim() }, Options);

    /// <summary>Reads a payload, or null when it is not one, has no text, or
    /// names a source that is not a catalogue.</summary>
    public static SynopsisLookupPayload? Parse(string json)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<SynopsisLookupPayload>(json, Options);
            return payload is null || string.IsNullOrWhiteSpace(payload.Text)
                || payload.Source is not (SynopsisSource.OpenLibrary or SynopsisSource.GoogleBooks or SynopsisSource.Trove)
                ? null : payload;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>The subject key of a <c>WorkSynopsisLookup</c> proposal: the work,
/// <c>work:{id}</c>.</summary>
public static class SynopsisLookupSubject
{
    private const string Prefix = "work:";

    public static string Key(int workId) => $"{Prefix}{workId}";

    public static bool TryParseWorkId(string subjectKey, out int workId)
    {
        workId = 0;
        return subjectKey.StartsWith(Prefix, StringComparison.Ordinal)
            && int.TryParse(subjectKey.AsSpan(Prefix.Length), out workId);
    }
}
