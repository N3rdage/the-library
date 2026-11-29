using System.Text.RegularExpressions;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>A way a catalogue synopsis can look messy.</summary>
public enum SynopsisMess
{
    /// <summary>HTML tags or entities left in the text.</summary>
    Markup,

    /// <summary>A quoted review with an attribution ("A triumph!" — The Times).</summary>
    ReviewQuote,

    /// <summary>Publisher's puffery: bestseller, "praise for", "now a major film", ...</summary>
    MarketingCopy,

    /// <summary>Ends with an ellipsis or mid-sentence.</summary>
    Truncated,

    /// <summary>Over <see cref="SynopsisMessRules.LongLength"/> characters.</summary>
    TooLong,
}

/// <summary>The cheap, no-AI check of whether a catalogue synopsis looks messy
/// enough to be worth a model call. Pure; the rules err towards flagging, since
/// the model may still answer that the text is fine.</summary>
public static partial class SynopsisMessRules
{
    /// <summary>A synopsis longer than this many characters is flagged as too long.</summary>
    public const int LongLength = 1500;

    private static readonly string[] MarketingPhrases =
    [
        "bestseller", "best-seller", "best seller", "bestselling", "best-selling",
        "praise for", "now a major", "soon to be a major", "critically acclaimed", "award-winning",
        "unputdownable", "page-turner", "page turner", "a must-read", "must read",
        "winner of the", "shortlisted for", "longlisted for", "copies sold", "million copies",
        "from the author of", "by the author of", "includes an excerpt", "bonus content", "reading group guide",
    ];

    /// <summary>True when <paramref name="text"/> shows any of the
    /// <see cref="SynopsisMess"/> signs; false for blank text.</summary>
    public static bool LooksMessy(string? text) => Check(text).Count > 0;

    /// <summary>The signs <paramref name="text"/> shows, in
    /// <see cref="SynopsisMess"/> order; none for blank text.</summary>
    public static IReadOnlyList<SynopsisMess> Check(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var trimmed = text.Trim();
        var found = new List<SynopsisMess>();

        if (TagRegex().IsMatch(trimmed) || EntityRegex().IsMatch(trimmed)) found.Add(SynopsisMess.Markup);
        if (ReviewQuoteRegex().IsMatch(trimmed)) found.Add(SynopsisMess.ReviewQuote);
        if (MarketingPhrases.Any(p => trimmed.Contains(p, StringComparison.OrdinalIgnoreCase))) found.Add(SynopsisMess.MarketingCopy);
        if (IsTruncated(trimmed)) found.Add(SynopsisMess.Truncated);
        if (trimmed.Length > LongLength) found.Add(SynopsisMess.TooLong);

        return found;
    }

    /// <summary>"markup", "a review quote", ... for a proposal's reason.</summary>
    public static string Describe(SynopsisMess mess) => mess switch
    {
        SynopsisMess.Markup => "leftover markup",
        SynopsisMess.ReviewQuote => "a review quote",
        SynopsisMess.MarketingCopy => "marketing copy",
        SynopsisMess.Truncated => "a cut-off ending",
        _ => "very long text",
    };

    // Ends with an ellipsis, or without sentence-ending punctuation (a closing
    // quote or bracket after it is fine).
    private static bool IsTruncated(string text)
    {
        if (text.EndsWith("...", StringComparison.Ordinal) || text.EndsWith('…')) return true;
        var end = text.TrimEnd('"', '\'', '”', '’', ')', ']', '»');
        return end.Length > 0 && end[^1] is not ('.' or '!' or '?');
    }

    [GeneratedRegex(@"</?[a-zA-Z][a-zA-Z0-9]*(\s[^<>]*)?/?>")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"&(#[0-9]{1,6}|#x[0-9a-fA-F]{1,6}|[a-zA-Z]{2,8});")]
    private static partial Regex EntityRegex();

    // A quotation (straight or curly double quotes) followed by a dash and a
    // capitalised attribution: "A triumph!" — The Times.
    [GeneratedRegex(@"[""“][^""”]{2,300}[""”]\s*(—|–|--|-|~)\s*(The\s+)?\p{Lu}")]
    private static partial Regex ReviewQuoteRegex();
}
