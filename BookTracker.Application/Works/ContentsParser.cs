using System.Text.RegularExpressions;

namespace BookTracker.Application.Works;

/// <summary>One line of a pasted table of contents: a work title and, when the
/// line named one, its author.</summary>
public sealed record ContentsLine(string Title, string? Author);

/// <summary>Turns a pasted or typed table of contents into lines, one work per
/// line, optionally <c>Title / Author</c>. Blank lines, leading list markers
/// (<c>1.</c>, <c>1)</c>, <c>-</c>, <c>*</c>, a bullet) and trailing page numbers
/// are dropped. A page number counts only after a dot leader or two or more
/// spaces (or a tab), so a title that ends in a number ("Fahrenheit 451") or is
/// only digits ("1984") is kept. The text splits on the last space-slash-space,
/// so a title with a bare slash ("AC/DC") stays whole. A repeated title (any
/// case) keeps its first line.</summary>
public static partial class ContentsParser
{
    public static IReadOnlyList<ContentsLine> Parse(string? text)
    {
        var lines = new List<ContentsLine>();
        if (string.IsNullOrWhiteSpace(text)) return lines;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = ListMarker().Replace(raw.Trim(), "");

            var page = PageNumber().Match(line);
            if (page.Success && page.Index > 0) line = line[..page.Index];

            // A separator with nothing after it ("Title /") is an empty author.
            if (line.EndsWith(" /", StringComparison.Ordinal)) line = line[..^2];

            var title = line;
            string? author = null;
            var cut = line.LastIndexOf(" / ", StringComparison.Ordinal);
            if (cut >= 0)
            {
                title = line[..cut];
                author = Collapse(line[(cut + 3)..]);
            }

            title = Collapse(title);
            if (title.Length == 0 || !seen.Add(title)) continue;

            lines.Add(new ContentsLine(title, author));
        }
        return lines;
    }

    private static string Collapse(string value) => Whitespace().Replace(value, " ").Trim();

    [GeneratedRegex(@"^(?:\d+[.)]|[-*•])\s+")]
    private static partial Regex ListMarker();

    [GeneratedRegex(@"(?:\s*\.{2,}\s*|\s{2,}|\t)\d+\s*$")]
    private static partial Regex PageNumber();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
