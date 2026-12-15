using System.Text;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services;

/// <summary>
/// What a photo of a book said, reduced to the fields that help order search candidates.
/// <see cref="Contributors"/> names every person the photo credited, editors included; each
/// earns a candidate the author fit when their surname is in its title or author.
/// </summary>
public sealed record BookCandidateHints(
    string? Title, string? Author, string? Publisher, int? Year, int? EditionNumber, BookFormat? Format = null,
    string? Subtitle = null, IReadOnlyList<string>? Contributors = null);

/// <summary>
/// Orders title/author search candidates by how well each fits what a photo said.
/// The order is by tiers, best first, each tier deciding only among candidates the
/// tiers above leave tied: title and author fit, then publisher, then year closeness,
/// then edition number, then format, then the narrower span of editions. A missing
/// hint is neutral in its tier, and so is a missing candidate value, except the year:
/// a candidate with no year ranks after those within ten years of the photo's year
/// and ahead of those further off (see YearFit). Tiers rather than a
/// weighted sum, so a flap naming a publisher and 1963 puts the 1963 house edition
/// ahead of the 1970s and 80s printings Open Library lists first, while a wrong
/// title from the right publisher never beats the right title. Ties keep the input
/// order.
/// </summary>
public static class BookCandidateRanker
{
    private static readonly HashSet<string> PublisherNoise =
        ["ltd", "limited", "inc", "co", "company", "and", "publishers", "publishing", "books", "the"];

    public static IReadOnlyList<BookSearchCandidate> Rank(
        IReadOnlyList<BookSearchCandidate> candidates, BookCandidateHints hints)
    {
        var title = Normalise(hints.Title);
        var author = Normalise(AuthorForMatching(hints.Author));
        var subtitle = Normalise(hints.Subtitle);
        var surnames = (hints.Contributors ?? [])
            .Select(name => Normalise(AuthorForMatching(name)))
            .Where(name => name.Length > 0)
            .Select(name => name.Split(' ')[^1])
            .Distinct()
            .ToList();
        var publisher = PublisherTokens(hints.Publisher);

        return candidates
            .Select(c => (
                Candidate: c,
                Fit: Fit(c, title, subtitle, author, surnames),
                Publisher: PublisherMatches(c, publisher),
                Year: YearFit(c, hints.Year),
                Number: hints.EditionNumber is { } n && c.EditionNumber == n ? 1 : 0,
                Format: hints.Format is { } f && BookFormatNormalizer.Normalize(c.Format, null) == f ? 1 : 0))
            .OrderByDescending(x => x.Fit)
            .ThenByDescending(x => x.Publisher)
            .ThenBy(x => x.Year.Distance)
            .ThenByDescending(x => x.Number)
            .ThenByDescending(x => x.Format)
            .ThenBy(x => x.Year.Width)
            .Select(x => x.Candidate)
            .ToList();
    }

    // A title page may split "Tennyson: Selected Poems" into a title and a subtitle, and a
    // catalogue may hold the two in its title or split them the same way, so a candidate
    // whose title and subtitle together hold both runs of words fits exactly.
    private static int Fit(BookSearchCandidate c, string title, string subtitle, string author, List<string> surnames)
    {
        var score = 0;
        var candidateTitle = Normalise(c.Title);
        var fullTitle = Normalise($"{c.Title} {c.Subtitle}");
        if (title.Length > 0 && candidateTitle.Length > 0)
        {
            if (candidateTitle == title
                || (subtitle.Length > 0 && ContainsWords(fullTitle, title) && ContainsWords(fullTitle, subtitle))) score += 2;
            else if (ContainsWords(candidateTitle, title) || ContainsWords(title, candidateTitle)) score += 1;
        }

        if ((author.Length > 0 && AuthorMatches(c.Author, author)) || NamesAnyContributor(c, fullTitle, surnames)) score += 1;
        return score;
    }

    // True when the surname of anyone the photo credited is a whole word of the candidate's
    // title, subtitle or authors, as in "chosen and edited by Michael Millgate".
    private static bool NamesAnyContributor(BookSearchCandidate c, string fullTitle, List<string> surnames)
    {
        if (surnames.Count == 0) return false;
        var authors = Normalise(c.Author);
        return surnames.Any(s => ContainsWords(fullTitle, s) || ContainsWords(authors, s));
    }

    // A name written "Surname, Firstname" is matched as "Firstname Surname".
    private static string? AuthorForMatching(string? author)
    {
        var parts = author?.Split(',');
        return parts is { Length: 2 } && parts.All(p => !string.IsNullOrWhiteSpace(p))
            ? $"{parts[1].Trim()} {parts[0].Trim()}"
            : author;
    }

    // True when the words of inner are a contiguous run of whole words in outer, so
    // "it" is not found in "little women".
    private static bool ContainsWords(string outer, string inner) =>
        $" {outer} ".Contains($" {inner} ", StringComparison.Ordinal);

    private static bool AuthorMatches(string? candidateAuthors, string author)
    {
        var surname = author.Split(' ')[^1];
        return (candidateAuthors ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Normalise)
            .Any(a => a == author || (a.Length > 0 && a.Split(' ')[^1] == surname));
    }

    private static int PublisherMatches(BookSearchCandidate c, string[] hint)
    {
        if (hint.Length == 0) return 0;
        return (c.Publishers ?? []).Select(PublisherTokens).Any(p => p.Length > 0 && (IsSubsequence(hint, p) || IsSubsequence(p, hint))) ? 1 : 0;
    }

    // True when every token of the shorter name appears, in order, in the longer one.
    private static bool IsSubsequence(string[] shorter, string[] longer)
    {
        if (shorter.Length > longer.Length) return false;
        var i = 0;
        foreach (var token in longer)
        {
            if (token == shorter[i] && ++i == shorter.Length) return true;
        }
        return false;
    }

    // Within this many years of the photo's year, a dated candidate still fits better
    // than one whose catalogue gave no year; further out, it fits worse.
    internal const int UndatedYearWindow = 10;

    // Distance is 0 inside the candidate's span of edition years, else the gap to the
    // nearer end. A candidate with no year sits just past the window: after every
    // candidate within UndatedYearWindow years, ahead of every one further away
    // (the key is doubled so the undated slot falls between two whole years). Width
    // breaks ties so an exact single-year edition beats a span that merely contains
    // the year; an undated candidate has the widest span.
    private static (int Distance, int Width) YearFit(BookSearchCandidate c, int? year)
    {
        if (year is not { } y) return (0, 0);
        var earliest = c.EarliestEditionYear ?? c.FirstPublishYear;
        var latest = c.LatestEditionYear ?? c.FirstPublishYear;
        if (earliest is not { } lo || latest is not { } hi) return (2 * UndatedYearWindow + 1, int.MaxValue);
        var distance = y < lo ? lo - y : y > hi ? y - hi : 0;
        return (2 * distance, hi - lo);
    }

    private static string[] PublisherTokens(string? publisher) =>
        Normalise(publisher).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => !PublisherNoise.Contains(t)).ToArray();

    private static string Normalise(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.ToLowerInvariant())
        {
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }

        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var start = words.Length > 1 && words[0] is "the" or "a" or "an" ? 1 : 0;
        return string.Join(' ', words.Skip(start));
    }
}
