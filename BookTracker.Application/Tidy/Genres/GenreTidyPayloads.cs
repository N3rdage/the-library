using System.Text.Json;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>The subject key of a genre proposal, <c>genre:{id}</c>.</summary>
public static class GenreSubject
{
    private const string Prefix = "genre:";

    public static string Key(int genreId) => Prefix + genreId;

    /// <summary>The genre id of a subject key, or null when it is not one.</summary>
    public static int? Parse(string subjectKey) =>
        subjectKey.StartsWith(Prefix, StringComparison.Ordinal) && int.TryParse(subjectKey.AsSpan(Prefix.Length), out var id)
            ? id
            : null;
}

/// <summary>
/// The payload of a <c>GenreMerge</c> proposal: the genre to merge away and the
/// one it merges into, each with its name at the time, as camelCase JSON in a
/// fixed property order with no whitespace. The names let the applier refuse a
/// proposal whose genres have been renamed since.
/// </summary>
public sealed record GenreMergePayload(int SourceId, string SourceName, int TargetId, string TargetName)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public string Serialize() => JsonSerializer.Serialize(this, Options);

    /// <summary>Reads a payload, or null when it is not one.</summary>
    public static GenreMergePayload? Parse(string json)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<GenreMergePayload>(json, Options);
            return payload?.SourceName is null || payload.TargetName is null ? null : payload;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// The payload of a <c>GenreRename</c> proposal: the genre, its name at the
/// time and the name proposed, as camelCase JSON in a fixed property order with
/// no whitespace.
/// </summary>
public sealed record GenreRenamePayload(int GenreId, string CurrentName, string ProposedName)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public string Serialize() => JsonSerializer.Serialize(this, Options);

    /// <summary>Reads a payload, or null when it is not one.</summary>
    public static GenreRenamePayload? Parse(string json)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<GenreRenamePayload>(json, Options);
            return payload?.CurrentName is null || payload.ProposedName is null ? null : payload;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
