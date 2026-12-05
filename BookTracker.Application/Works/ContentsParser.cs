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
    /// <summary>The most lines one table of contents may have, blank lines
    /// included. Every route and page that takes contents text or lines refuses
    /// more than this.</summary>
    public const int MaxLines = 500;

    public static string TooManyLinesMessage => $"Use at most {MaxLines} lines.";

    /// <summary>True when the text has more than <see cref="MaxLines"/> lines;
    /// trailing blank lines do not count.</summary>
    public static bool ExceedsMaxLines(string? text) =>
        text is not null && text.AsSpan().TrimEnd().Count('\n') >= MaxLines;

    public static IReadOnlyList<ContentsLine> Parse(string? text)
    {
        var lines = new List<ContentsLine>();
        if (string.IsNullOrWhiteSpace(text)) return lines;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = ListMarker().Replace(raw.Trim(), "");

            var pageStart = PageNumberStart(line);
            if (pageStart > 0) line = line[..pageStart];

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

    // Where a trailing page number (with its dot leader or gap) starts, or -1.
    // Scanned from the end in one pass: a regex for this backtracks badly on a
    // long run of spaces that is not followed by digits.
    private static int PageNumberStart(string line)
    {
        var end = line.AsSpan().TrimEnd().Length;
        var digits = end;
        while (digits > 0 && char.IsDigit(line[digits - 1])) digits--;
        if (digits == end) return -1;

        var gap = digits;
        while (gap > 0 && char.IsWhiteSpace(line[gap - 1])) gap--;

        var dots = gap;
        while (dots > 0 && line[dots - 1] == '.') dots--;
        if (gap - dots >= 2)
        {
            while (dots > 0 && char.IsWhiteSpace(line[dots - 1])) dots--;
            return dots;
        }

        var gapLength = digits - gap;
        return gapLength >= 2 || (gapLength == 1 && line[gap] == '\t') ? gap : -1;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
