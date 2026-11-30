using System.Text.RegularExpressions;

namespace BookTracker.Web.Services;

/// <summary>Reads the edition number out of an Open Library edition statement.</summary>
public static partial class EditionStatementParser
{
    private static readonly string[] Ordinals =
        ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth"];

    /// <summary>"1st ed.", "2nd edition", "Third Edition" and "first edition" give 1, 2, 3 and 1; anything else gives null.</summary>
    public static int? ParseNumber(string? statement)
    {
        if (string.IsNullOrWhiteSpace(statement)) return null;
        var match = OrdinalRegex().Match(statement);
        if (!match.Success) return null;

        if (match.Groups["digits"].Success)
        {
            return int.TryParse(match.Groups["digits"].Value, out var n) && n > 0 ? n : null;
        }

        var index = Array.IndexOf(Ordinals, match.Groups["word"].Value.ToLowerInvariant());
        return index < 0 ? null : index + 1;
    }

    [GeneratedRegex(@"\b(?:(?<digits>[0-9]{1,2})(?:st|nd|rd|th)|(?<word>first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth))\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex OrdinalRegex();
}
