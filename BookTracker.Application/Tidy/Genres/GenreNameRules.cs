using System.Text;
using BookTracker.Application.Genres;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>How two genre names came to match.</summary>
public enum GenreNameMatch
{
    None,

    /// <summary>The normalised names are equal.</summary>
    SameName,

    /// <summary>The normalised names differ by one character.</summary>
    OneCharacterApart,
}

/// <summary>A genre to merge into another, and the rule that paired them.</summary>
public sealed record GenreMergeCandidate(GenreListItem Source, GenreListItem Target, GenreNameMatch Match);

/// <summary>
/// The tidy-up rules for genre names, pure functions so they are checked
/// without a database.
///
/// Normalising: lower case; "&amp;" read as "and"; everything but letters and
/// digits dropped (spaces, hyphens and other punctuation); then one trailing
/// plural dropped ("ies" becomes "y"; "es" after s, x, z, ch or sh; a final
/// "s" not after another "s"). Two names are <see cref="GenreNameMatch.SameName"/>
/// when the results are equal, and <see cref="GenreNameMatch.OneCharacterApart"/>
/// when both are at least <see cref="MinFuzzyLength"/> characters and one
/// insertion, deletion or substitution makes them equal.
///
/// Tidy name: leading and trailing whitespace removed and runs of whitespace
/// collapsed; a name whose letters are all lower case, or all upper case with
/// more than three letters, then has each word capitalised, except "and", "of",
/// "the" and "in" after the first word. A name in mixed case keeps its casing.
/// </summary>
public static class GenreNameRules
{
    public const int MinFuzzyLength = 6;

    private static readonly HashSet<string> Connectives = new(StringComparer.Ordinal) { "and", "of", "the", "in" };
    private static readonly string[] EsEndings = ["ses", "xes", "zes", "ches", "shes"];

    public static string Normalise(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.Replace("&", " and ", StringComparison.Ordinal))
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));

        var key = sb.ToString();
        if (key.Length > 3 && key.EndsWith("ies", StringComparison.Ordinal)) return key[..^3] + "y";
        if (EsEndings.Any(e => key.Length > e.Length && key.EndsWith(e, StringComparison.Ordinal))) return key[..^2];
        if (key.Length > 1 && key.EndsWith('s') && !key.EndsWith("ss", StringComparison.Ordinal)) return key[..^1];
        return key;
    }

    public static GenreNameMatch Match(string a, string b)
    {
        var (x, y) = (Normalise(a), Normalise(b));
        if (x.Length == 0 || y.Length == 0) return GenreNameMatch.None;
        if (x == y) return GenreNameMatch.SameName;
        return x.Length >= MinFuzzyLength && y.Length >= MinFuzzyLength && OneEditApart(x, y)
            ? GenreNameMatch.OneCharacterApart
            : GenreNameMatch.None;
    }

    /// <summary>The merges to propose, one per source genre, by source id.
    /// The genre with fewer works merges into the other, a tie sending the
    /// higher id into the lower; a genre is never paired with its own ancestor
    /// or descendant. A source that matches several genres goes to the best
    /// match: a same-name match before a one-character one, then the genre with
    /// most works, then the lowest id.</summary>
    public static IReadOnlyList<GenreMergeCandidate> FindMerges(IReadOnlyList<GenreListItem> genres)
    {
        var byId = genres.ToDictionary(g => g.Id);
        var candidates = new List<GenreMergeCandidate>();
        for (var i = 0; i < genres.Count; i++)
            for (var j = i + 1; j < genres.Count; j++)
            {
                var (a, b) = (genres[i], genres[j]);
                var match = Match(a.Name, b.Name);
                if (match == GenreNameMatch.None || IsAncestor(a.Id, b, byId) || IsAncestor(b.Id, a, byId)) continue;

                var aIsSource = a.WorkCount != b.WorkCount ? a.WorkCount < b.WorkCount : a.Id > b.Id;
                candidates.Add(aIsSource ? new(a, b, match) : new(b, a, match));
            }

        return candidates
            .GroupBy(c => c.Source.Id)
            .Select(g => g.OrderBy(c => c.Match).ThenByDescending(c => c.Target.WorkCount).ThenBy(c => c.Target.Id).First())
            .OrderBy(c => c.Source.Id)
            .ToList();
    }

    /// <summary>The name with its whitespace tidied and, for an all lower-case
    /// or all upper-case name, its words capitalised.</summary>
    public static string TidyName(string name)
    {
        var collapsed = CollapseWhitespace(name);
        var letters = collapsed.Where(char.IsLetter).ToList();
        if (letters.Count == 0) return collapsed;

        var allLower = letters.All(char.IsLower);
        var allUpper = letters.All(char.IsUpper) && letters.Count > 3;
        if (!allLower && !allUpper) return collapsed;

        return string.Join(' ', collapsed.Split(' ').Select((word, index) =>
            index > 0 && Connectives.Contains(word.ToLowerInvariant()) ? word.ToLowerInvariant() : Capitalise(word)));
    }

    public static string CollapseWhitespace(string name) =>
        string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // Upper-cases the first letter and lower-cases the rest, past any leading
    // punctuation such as the bracket of "(epic)".
    private static string Capitalise(string word)
    {
        var at = 0;
        while (at < word.Length && !char.IsLetter(word[at])) at++;
        return at == word.Length ? word : word[..at] + char.ToUpperInvariant(word[at]) + word[(at + 1)..].ToLowerInvariant();
    }

    private static bool IsAncestor(int ancestorId, GenreListItem genre, Dictionary<int, GenreListItem> byId)
    {
        var seen = new HashSet<int> { genre.Id };
        while (genre.ParentGenreId is { } parentId && byId.TryGetValue(parentId, out var parent) && seen.Add(parentId))
        {
            if (parentId == ancestorId) return true;
            genre = parent;
        }
        return false;
    }

    private static bool OneEditApart(string x, string y)
    {
        if (Math.Abs(x.Length - y.Length) > 1) return false;
        var i = 0;
        while (i < x.Length && i < y.Length && x[i] == y[i]) i++;
        if (x.Length == y.Length) return x[(i + 1)..] == y[(i + 1)..];
        var (longer, shorter) = x.Length > y.Length ? (x, y) : (y, x);
        return longer[(i + 1)..] == shorter[i..];
    }
}
