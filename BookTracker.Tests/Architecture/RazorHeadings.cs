using System.Text.RegularExpressions;

namespace BookTracker.Tests.Architecture;

/// <summary>
/// Reads the heading outline a Razor page writes in its own markup: plain
/// <c>h1</c>-<c>h6</c> elements and <c>MudText</c> (which renders the element
/// its <c>Typo</c> names, <c>Typo.h4</c> as an <c>h4</c>, unless
/// <c>HtmlTag</c> overrides it).
/// </summary>
internal static class RazorHeadings
{
    private static readonly Regex TypoHeading = new(
        @"\sTypo\s*=\s*""Typo\.h([1-6])""", RegexOptions.CultureInvariant);

    private static readonly Regex HtmlTag = new(
        @"\sHtmlTag\s*=\s*""([^""]*)""", RegexOptions.CultureInvariant);

    /// <summary>Returns the 1-based line and level of each heading, in document order.</summary>
    public static IReadOnlyList<(int Line, int Level)> Find(string razor)
    {
        var headings = new List<(int Line, int Level)>();
        var line = 1;
        for (var i = 0; i < razor.Length; i++)
        {
            if (razor[i] == '\n')
            {
                line++;
            }
            else if (razor[i] == '<' && LevelAt(razor, i) is { } level)
            {
                headings.Add((line, level));
            }
        }

        return headings;
    }

    /// <summary>
    /// Describes what is wrong with a page's outline: no h1, more than one,
    /// or a level that skips one going down. Empty when the outline is sound.
    /// </summary>
    public static IReadOnlyList<string> Problems(string razor)
    {
        var headings = Find(razor);
        var problems = new List<string>();
        if (headings.Count(h => h.Level == 1) == 0)
        {
            problems.Add("no h1");
        }

        var previous = 0;
        var seenH1 = false;
        foreach (var (line, level) in headings)
        {
            if (level == 1 && seenH1)
            {
                problems.Add($"line {line}: a second h1");
            }
            else if (level > previous + 1 && previous > 0)
            {
                problems.Add($"line {line}: h{level} follows h{previous}");
            }

            seenH1 |= level == 1;
            previous = level;
        }

        return problems;
    }

    private static int? LevelAt(string razor, int index)
    {
        for (var level = 1; level <= 6; level++)
        {
            if (RazorAccessibleNames.StartsTag(razor, index, $"h{level}"))
            {
                return level;
            }
        }

        if (!RazorAccessibleNames.StartsTag(razor, index, "MudText"))
        {
            return null;
        }

        var element = razor[index..RazorAccessibleNames.ElementEnd(razor, index + 1 + "MudText".Length)];
        if (HtmlTag.Match(element) is { Success: true } tag)
        {
            return tag.Groups[1].Value is ['h' or 'H', >= '1' and <= '6'] name ? name[1] - '0' : null;
        }

        return TypoHeading.Match(element) is { Success: true } typo ? int.Parse(typo.Groups[1].Value) : null;
    }
}
