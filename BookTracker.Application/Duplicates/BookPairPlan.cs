using BookTracker.Data.Models;

namespace BookTracker.Application.Duplicates;

/// <summary>The fields that say whether two editions are the same printing.</summary>
public interface IEditionPrinting
{
    string? Isbn { get; }
    BookFormat Format { get; }
    int? PublisherId { get; }
    DateOnly? DatePrinted { get; }
}

/// <summary>The one place the edition-matching rules are written: the duplicate
/// report uses <see cref="IsReportedDuplicate"/> and the book-pair outcomes use
/// <see cref="IsSamePrinting"/>.</summary>
public static class EditionPrintingMatch
{
    /// <summary>True when the report flags the two editions as duplicates of each
    /// other once they sit on the same book and share no ISBN: neither has an
    /// ISBN, and format, publisher and date printed are all equal.</summary>
    public static bool IsReportedDuplicate(IEditionPrinting a, IEditionPrinting b) =>
        !HasIsbn(a) && !HasIsbn(b)
        && a.Format == b.Format
        && a.PublisherId == b.PublisherId
        && a.DatePrinted == b.DatePrinted;

    /// <summary>True when the two editions can be one printing: the format and
    /// the edition number are equal (a blank edition number matches only a blank
    /// one, because merging editions does not carry the number across), and none
    /// of ISBN, publisher and date printed conflict (each is equal, or blank on at
    /// least one side).</summary>
    public static bool IsSamePrinting(DuplicateBookEdition a, DuplicateBookEdition b) =>
        a.Format == b.Format
        && a.EditionNumber == b.EditionNumber
        && Compatible(HasIsbn(a) ? a.Isbn!.Trim() : null, HasIsbn(b) ? b.Isbn!.Trim() : null)
        && Compatible(a.PublisherId, b.PublisherId)
        && Compatible(a.DatePrinted, b.DatePrinted);

    public static bool HasIsbn(IEditionPrinting e) => !string.IsNullOrWhiteSpace(e.Isbn);

    private static bool Compatible<T>(T? x, T? y) where T : struct, IEquatable<T> =>
        x is null || y is null || x.Value.Equals(y.Value);

    private static bool Compatible(string? x, string? y) =>
        x is null || y is null || string.Equals(x, y, StringComparison.Ordinal);
}

/// <summary>An edition of the surviving book paired with an edition of the other
/// book.</summary>
public sealed record EditionPairing(int WinnerEditionId, int LoserEditionId);

/// <summary>What merging two duplicate books does to their editions, worked out
/// from the pair's editions alone.</summary>
/// <param name="Merges">Editions to merge for "same book, two copies": each edition
/// of the other book into the same-printing edition of the survivor, one-to-one.</param>
/// <param name="Dismissals">Edition pairs to dismiss for "different editions": the
/// pairs the report would flag once both editions are on the survivor.</param>
public sealed record BookPairPlan(
    IReadOnlyList<EditionPairing> Merges,
    IReadOnlyList<EditionPairing> Dismissals)
{
    /// <summary>Edition pairs to dismiss after the merges of "same book, two copies":
    /// the report-flagged pairs whose edition of the other book is not merged away
    /// (they look alike but are not the same printing, e.g. a different edition
    /// number).</summary>
    public IReadOnlyList<EditionPairing> DismissalsAfterMerges =>
        Dismissals.Where(d => Merges.All(m => m.LoserEditionId != d.LoserEditionId)).ToList();

    public static BookPairPlan For(DuplicateBookView survivor, DuplicateBookView other)
    {
        var winners = survivor.Editions.OrderBy(e => e.Id).ToList();
        var losers = other.Editions.OrderBy(e => e.Id).ToList();

        var dismissals = (from w in winners
                          from l in losers
                          where EditionPrintingMatch.IsReportedDuplicate(w, l)
                          select new EditionPairing(w.Id, l.Id)).ToList();

        // Exact (report-style) matches claim their editions first, so a looser
        // match never takes an edition a stricter pairing needed.
        var merges = new List<EditionPairing>();
        var usedWinners = new HashSet<int>();
        var usedLosers = new HashSet<int>();
        Match((a, b) => EditionPrintingMatch.IsReportedDuplicate(a, b) && EditionPrintingMatch.IsSamePrinting(a, b));
        Match(EditionPrintingMatch.IsSamePrinting);

        return new BookPairPlan(merges, dismissals);

        void Match(Func<DuplicateBookEdition, DuplicateBookEdition, bool> isMatch)
        {
            foreach (var w in winners.Where(w => !usedWinners.Contains(w.Id)))
            {
                var l = losers.FirstOrDefault(l => !usedLosers.Contains(l.Id) && isMatch(w, l));
                if (l is null) continue;
                usedWinners.Add(w.Id);
                usedLosers.Add(l.Id);
                merges.Add(new EditionPairing(w.Id, l.Id));
            }
        }
    }
}
