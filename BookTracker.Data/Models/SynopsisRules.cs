namespace BookTracker.Data.Models;

/// <summary>The synopsis rules Work and Book share: plain text up to
/// <see cref="MaxLength"/> characters, trimmed, blank stored as null with
/// source None, and a non-blank text always carrying a source.</summary>
public static class SynopsisRules
{
    public const int MaxLength = 4000;

    internal static (string? Text, SynopsisSource Source) Normalise(string? text, SynopsisSource source)
    {
        var trimmed = text.TrimToNull();
        if (trimmed is null) return (null, SynopsisSource.None);
        if (trimmed.Length > MaxLength)
            throw new DomainRuleException($"A synopsis can be at most {MaxLength} characters.");
        if (source == SynopsisSource.None)
            throw new DomainRuleException("A synopsis needs to say where it came from.");
        return (trimmed, source);
    }

    /// <summary>True when <paramref name="text"/>, trimmed, is exactly the
    /// stored synopsis (ordinal, so a change of case counts as an edit).</summary>
    internal static bool IsUnchanged(string? stored, string? text) =>
        string.Equals(stored, text.TrimToNull(), StringComparison.Ordinal);
}
