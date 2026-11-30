using System.Text.RegularExpressions;

namespace BookTracker.Tests.Architecture;

/// <summary>
/// Finds element tags in Razor markup that put <c>Color.Secondary</c> (brass) on text:
/// any <c>MudText</c> or <c>MudLink</c>, and a <c>MudButton</c> or <c>MudChip</c> that is
/// not <c>Variant.Filled</c> (a filled one carries ink on a brass fill).
/// </summary>
internal static class RazorBrassText
{
    private static readonly Regex TagStart = new(
        @"<(MudText|MudLink|MudButton|MudChip)(?=[\s/>])", RegexOptions.CultureInvariant);

    private static readonly Regex SecondaryColor = new(
        @"\bColor\s*=\s*""@?Color\.Secondary""", RegexOptions.CultureInvariant);

    private static readonly Regex FilledVariant = new(
        @"\bVariant\s*=\s*""@?Variant\.Filled""", RegexOptions.CultureInvariant);

    /// <summary>Returns the 1-based line and tag name of each offending start tag.</summary>
    public static IReadOnlyList<(int Line, string Tag)> Find(string razor)
    {
        var found = new List<(int Line, string Tag)>();
        foreach (Match start in TagStart.Matches(razor))
        {
            var tag = razor[start.Index..TagEnd(razor, start.Index)];
            if (!SecondaryColor.IsMatch(tag))
            {
                continue;
            }

            var name = start.Groups[1].Value;
            var filled = FilledVariant.IsMatch(tag);
            if (name is "MudButton" or "MudChip" && filled)
            {
                continue;
            }

            var line = 1 + razor.Take(start.Index).Count(c => c == '\n');
            found.Add((line, name));
        }

        return found;
    }

    // Index just past the '>' that closes the start tag, skipping any '>' inside a quoted
    // attribute value (such as the arrow in a lambda).
    private static int TagEnd(string razor, int from)
    {
        var quote = '\0';
        for (var i = from; i < razor.Length; i++)
        {
            var c = razor[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
            }
            else if (c == '"')
            {
                quote = c;
            }
            else if (c == '>')
            {
                return i + 1;
            }
        }

        return razor.Length;
    }
}
