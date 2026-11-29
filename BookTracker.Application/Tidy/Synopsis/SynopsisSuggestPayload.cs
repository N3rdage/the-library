using System.Text.Json;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>
/// The payload of a <c>WorkSynopsisSuggest</c> proposal: the work, the
/// suggested text, and what the text rests on, as camelCase JSON in a fixed
/// property order with no whitespace (<c>workId</c>, <c>text</c>,
/// <c>basis</c>). The basis is always <see cref="ModelKnowledge"/>: these works
/// have no catalogue text, so the model wrote from its own knowledge alone. The
/// subject is the work (<see cref="SynopsisLookupSubject"/>). The proposal's
/// fingerprint hashes the payload as written, so the same suggestion must
/// always be written the same way.
/// </summary>
public sealed record SynopsisSuggestPayload(int WorkId, string Text, string Basis = SynopsisSuggestPayload.ModelKnowledge)
{
    /// <summary>The basis of every suggestion of this kind.</summary>
    public const string ModelKnowledge = "modelKnowledge";

    /// <summary>The note /tidy shows beside a suggestion with this basis.</summary>
    public const string ModelKnowledgeNote = "Written from the model's own knowledge; no catalogue text.";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(SynopsisSuggestPayload payload) =>
        JsonSerializer.Serialize(payload with { Text = payload.Text.Trim() }, Options);

    /// <summary>Reads a payload, or null when it is not one, its text is blank,
    /// or its basis is not <see cref="ModelKnowledge"/>.</summary>
    public static SynopsisSuggestPayload? Parse(string json)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<SynopsisSuggestPayload>(json, Options);
            return payload is null || string.IsNullOrWhiteSpace(payload.Text) || payload.Basis != ModelKnowledge
                ? null : payload;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
