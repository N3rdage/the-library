namespace BookTracker.Data.Models;

/// <summary>The synopsis rules Work and Book share: plain text up to
/// <see cref="MaxLength"/> characters, line endings as <c>\n</c>, trimmed, blank stored as null with
/// source None, and a non-blank text always carrying a source.</summary>
public static class SynopsisRules
{
    public const int MaxLength = 4000;

    internal static (string? Text, SynopsisSource Source) Normalise(string? text, SynopsisSource source)
    {
        var trimmed = NormaliseLineEndings(text).TrimToNull();
        if (trimmed is null) return (null, SynopsisSource.None);
        if (trimmed.Length > MaxLength)
            throw new DomainRuleException($"A synopsis can be at most {MaxLength} characters.");
        if (source == SynopsisSource.None)
            throw new DomainRuleException("A synopsis needs to say where it came from.");
        return (trimmed, source);
    }

    /// <summary>True when <paramref name="text"/>, with line endings normalised
    /// and trimmed, is exactly the stored synopsis (ordinal, so a change of case
    /// counts as an edit).</summary>
    internal static bool IsUnchanged(string? stored, string? text) =>
        string.Equals(NormaliseLineEndings(stored), NormaliseLineEndings(text).TrimToNull(), StringComparison.Ordinal);

    // CRLF and lone CR become LF, so text a browser editor sends back with
    // different line endings is not mistaken for an edit.
    private static string? NormaliseLineEndings(string? text) =>
        text?.Replace("\r\n", "\n").Replace('\r', '\n');
}
