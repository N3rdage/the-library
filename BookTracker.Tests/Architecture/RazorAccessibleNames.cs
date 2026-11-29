using System.Text.RegularExpressions;

namespace BookTracker.Tests.Architecture;

/// <summary>
/// Finds Razor elements that have no accessible name: an icon-only button
/// without <c>aria-label</c> (a <c>title</c> does not count) or an image
/// without <c>alt</c> (a screen reader reads the URL instead).
/// </summary>
internal static class RazorAccessibleNames
{
    private static readonly (string Tag, Regex Required)[] Rules =
    [
        ("MudIconButton", NonBlankAttributeNamed("aria-label")),
        ("MudToggleIconButton", NonBlankAttributeNamed("aria-label")),
        ("img", AttributeNamed("alt")),
        ("MudImage", AttributeNamed("alt")),
    ];

    /// <summary>Returns the 1-based line and tag name of each element missing its required attribute.</summary>
    public static IReadOnlyList<(int Line, string Tag)> FindOffenders(string razor)
    {
        var offenders = new List<(int Line, string Tag)>();
        var line = 1;
        for (var i = 0; i < razor.Length; i++)
        {
            if (razor[i] == '\n')
            {
                line++;
                continue;
            }

            if (razor[i] != '<')
            {
                continue;
            }

            foreach (var (tag, required) in Rules)
            {
                if (!StartsTag(razor, i, tag))
                {
                    continue;
                }

                var element = razor[i..ElementEnd(razor, i + 1 + tag.Length)];
                if (!required.IsMatch(element))
                {
                    offenders.Add((line, tag));
                }

                break;
            }
        }

        return offenders;
    }

    private static Regex AttributeNamed(string name) =>
        new($@"\s{Regex.Escape(name)}\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The value, double or single quoted, must hold a non-blank character:
    // aria-label="" gives the button no name.
    private static Regex NonBlankAttributeNamed(string name) =>
        new($@"\s{Regex.Escape(name)}\s*=\s*(?:""[^""]*[^""\s][^""]*""|'[^']*[^'\s][^']*')",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool StartsTag(string text, int index, string tag) =>
        string.CompareOrdinal(text, index + 1, tag, 0, tag.Length) == 0
        && (index + 1 + tag.Length >= text.Length || IsTagNameEnd(text[index + 1 + tag.Length]));

    private static bool IsTagNameEnd(char c) => char.IsWhiteSpace(c) || c is '>' or '/';

    // Index just past the '>' that closes the element, skipping '>' inside
    // double- or single-quoted values and the '=>' of lambdas.
    private static int ElementEnd(string text, int from)
    {
        var quote = '\0';
        for (var i = from; i < text.Length; i++)
        {
            var c = text[i];
            if (quote == '\0' && c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == quote)
            {
                quote = '\0';
            }
            else if (c == '>' && quote == '\0' && text[i - 1] != '=')
            {
                return i + 1;
            }
        }

        return text.Length;
    }
}
