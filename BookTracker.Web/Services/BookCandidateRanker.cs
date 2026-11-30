using System.Text;

namespace BookTracker.Web.Services;

/// <summary>What a photo of a book said, reduced to the fields that help order search candidates.</summary>
public sealed record BookCandidateHints(string? Title, string? Author, string? Publisher, int? Year, int? EditionNumber);

/// <summary>
/// Orders title/author search candidates by how well each fits what a photo said.
/// The order is by tiers, best first, each tier deciding only among candidates the
/// tiers above leave tied: title and author fit, then publisher, then year closeness
/// (narrower span of editions first within equal distance). Tiers rather than a
/// weighted sum, so a flap naming a publisher and 1963 puts the 1963 house edition
/// ahead of the 1970s and 80s printings Open Library lists first, while a wrong
/// title from the right publisher never beats the right title. Ties keep the input
/// order. Edition number and format join the tiers when candidates carry them.
/// </summary>
public static class BookCandidateRanker
{
    private static readonly HashSet<string> PublisherNoise =
        ["ltd", "limited", "inc", "co", "company", "and", "publishers", "publishing", "books", "the"];

    public static IReadOnlyList<BookSearchCandidate> Rank(
        IReadOnlyList<BookSearchCandidate> candidates, BookCandidateHints hints)
    {
        var title = Normalise(hints.Title);
        var author = Normalise(hints.Author);
        var publisher = PublisherTokens(hints.Publisher);

        return candidates
            .Select(c => (Candidate: c, Fit: Fit(c, title, author), Publisher: PublisherMatches(c, publisher), Year: YearFit(c, hints.Year)))
            .OrderByDescending(x => x.Fit)
            .ThenByDescending(x => x.Publisher)
            .ThenBy(x => x.Year.Distance)
            .ThenBy(x => x.Year.Width)
            .Select(x => x.Candidate)
            .ToList();
    }

    private static int Fit(BookSearchCandidate c, string title, string author)
    {
        var score = 0;
        var candidateTitle = Normalise(c.Title);
        if (title.Length > 0 && candidateTitle.Length > 0)
        {
            if (candidateTitle == title) score += 2;
            else if (candidateTitle.Contains(title) || title.Contains(candidateTitle)) score += 1;
        }

        if (author.Length > 0 && AuthorMatches(c.Author, author)) score += 1;
        return score;
    }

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

    // Distance is 0 inside the candidate's span of edition years, else the gap to the
    // nearer end; a candidate with no year is the worst fit. Width breaks ties so an
    // exact single-year edition beats a span that merely contains the year.
    private static (int Distance, int Width) YearFit(BookSearchCandidate c, int? year)
    {
        if (year is not { } y) return (0, 0);
        var earliest = c.EarliestEditionYear ?? c.FirstPublishYear;
        var latest = c.LatestEditionYear ?? c.FirstPublishYear;
        if (earliest is not { } lo || latest is not { } hi) return (int.MaxValue, int.MaxValue);
        var distance = y < lo ? lo - y : y > hi ? y - hi : 0;
        return (distance, hi - lo);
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
