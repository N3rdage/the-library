using System.Text.RegularExpressions;
using BookTracker.Application.Duplicates;

namespace BookTracker.Application.Tidy.Works;

/// <summary>
/// The rule for a title that is nearly, but not exactly, one already on a
/// book: the same work misspelt. Titles are compared in a loose form (lower
/// case, punctuation and symbols to spaces, spacing collapsed) and again with a
/// leading article removed, and the smaller optimal-string-alignment distance
/// (insertions, deletions, substitutions and adjacent transpositions, each
/// cost 1) is taken. A pair is near when the titles are not identical, the
/// distance is at most 1 when the shortest of the four forms has 8 or more
/// characters or at most 2 for 20 or more, and the digits of the two titles are the same. Authors
/// must agree on their normalised first author unless either side has none.
/// </summary>
public static class NearTitleMatch
{
    private static readonly Regex PunctuationAndSymbols = new(@"[\p{P}\p{S}]", RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>True when the two titles and first authors describe the same
    /// work spelt differently.</summary>
    public static bool IsNear(string? titleA, string? authorA, string? titleB, string? authorB) =>
        AuthorsAgree(authorA, authorB) && IsNearTitle(titleA, titleB);

    public static bool IsNearTitle(string? a, string? b)
    {
        var looseA = Loose(a);
        var looseB = Loose(b);
        if (looseA.Length == 0 || looseB.Length == 0) return false;

        var strippedA = DuplicateNormalization.Title(a);
        var strippedB = DuplicateNormalization.Title(b);
        if (looseA == looseB || strippedA == strippedB) return false;

        if (!Digits(looseA).SequenceEqual(Digits(looseB))) return false;

        // The allowance follows the shortest form of either title, so a short
        // title that only reaches 8 characters through its article ("The Rats"
        // against "The Cats") is not near.
        var shortest = Math.Min(Math.Min(looseA.Length, looseB.Length), Math.Min(strippedA.Length, strippedB.Length));
        var allowed = shortest >= 20 ? 2 : shortest >= 8 ? 1 : 0;
        if (allowed == 0) return false;

        return Math.Min(Distance(looseA, looseB), Distance(strippedA, strippedB)) <= allowed;
    }

    private static bool AuthorsAgree(string? a, string? b)
    {
        var na = DuplicateNormalization.Author(a);
        var nb = DuplicateNormalization.Author(b);
        return na.Length == 0 || nb.Length == 0 || na == nb;
    }

    private static string Loose(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        var depunct = PunctuationAndSymbols.Replace(title.ToLowerInvariant(), " ");
        return Whitespace.Replace(depunct, " ").Trim();
    }

    private static string Digits(string s) => new(s.Where(char.IsDigit).ToArray());

    /// <summary>Optimal string alignment distance.</summary>
    public static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        }
        return d[a.Length, b.Length];
    }
}
