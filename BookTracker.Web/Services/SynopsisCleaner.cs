using System.Net;
using System.Text.RegularExpressions;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services;

/// <summary>Turns the description a catalogue returns (often HTML, with entities
/// and ragged whitespace) into the plain text a synopsis holds: tags removed,
/// entities decoded, spacing tidied, and cut to <see cref="SynopsisRules.MaxLength"/>
/// at a word boundary.</summary>
public static partial class SynopsisCleaner
{
    private const string Ellipsis = "…";

    /// <summary>The cleaned text, or null when nothing is left.</summary>
    public static string? Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var text = BreakTagRegex().Replace(raw, "\n");
        text = ParagraphTagRegex().Replace(text, "\n\n");
        text = AnyTagRegex().Replace(text, "");
        text = WebUtility.HtmlDecode(text);
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        text = SpacesRegex().Replace(text, " ");
        text = string.Join('\n', text.Split('\n').Select(line => line.Trim()));
        text = BlankLinesRegex().Replace(text, "\n\n").Trim();

        if (text.Length == 0) return null;
        return text.Length <= SynopsisRules.MaxLength ? text : CutAtWord(text);
    }

    private static string CutAtWord(string text)
    {
        var room = SynopsisRules.MaxLength - Ellipsis.Length;
        var cut = text[..room];
        // Back up to the last whitespace unless the cut already falls between
        // words or the text is one unbroken run.
        var lastBreak = cut.LastIndexOfAny([' ', '\n']);
        if (lastBreak > 0 && !char.IsWhiteSpace(text[room])) cut = cut[..lastBreak];
        return cut.TrimEnd() + Ellipsis;
    }

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakTagRegex();

    [GeneratedRegex(@"</?p(\s[^>]*)?>", RegexOptions.IgnoreCase)]
    private static partial Regex ParagraphTagRegex();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex AnyTagRegex();

    [GeneratedRegex(@"[ \t ]+")]
    private static partial Regex SpacesRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLinesRegex();
}
