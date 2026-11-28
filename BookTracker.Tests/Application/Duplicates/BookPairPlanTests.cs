using BookTracker.Application.Duplicates;
using BookTracker.Data.Models;

namespace BookTracker.Tests.Application.Duplicates;

[Trait("Category", TestCategories.Unit)]
public class BookPairPlanTests
{
    private static readonly DateOnly D2019 = new(2019, 3, 1);
    private static readonly DateOnly D2020 = new(2020, 3, 1);

    private static DuplicateBookEdition Ed(
        int id,
        string? isbn = null,
        BookFormat format = BookFormat.Hardcover,
        int? publisherId = null,
        DateOnly? date = null,
        int? editionNumber = null,
        params string?[] copyLabels) =>
        new(id, isbn, format, publisherId, publisherId is null ? null : $"Pub {publisherId}", date,
            DatePrecision.Day, editionNumber,copyLabels.Length == 0 ? new string?[] { null } : copyLabels);

    private static DuplicateBookView Book(int id, params DuplicateBookEdition[] editions) =>
        new(id, $"Book {id}", "Author", editions.Length, editions.Sum(e => e.CopyLabels.Count), DateTime.UtcNow, editions);

    private static BookPairPlan Plan(DuplicateBookView survivor, DuplicateBookView other) =>
        BookPairPlan.For(survivor, other);

    private static (int, int)[] Merges(BookPairPlan p) => p.Merges.Select(m => (m.WinnerEditionId, m.LoserEditionId)).ToArray();
    private static (int, int)[] Dismissals(BookPairPlan p) => p.Dismissals.Select(m => (m.WinnerEditionId, m.LoserEditionId)).ToArray();

    // ─── same printing ────────────────────────────────────────────────

    [Fact]
    public void Identical_editions_merge()
    {
        var plan = Plan(Book(1, Ed(10, publisherId: 5, date: D2019)), Book(2, Ed(20, publisherId: 5, date: D2019)));

        Assert.Equal([(10, 20)], Merges(plan));
    }

    [Fact]
    public void Different_format_never_merges()
    {
        var plan = Plan(Book(1, Ed(10, format: BookFormat.Hardcover)), Book(2, Ed(20, format: BookFormat.TradePaperback)));

        Assert.Empty(plan.Merges);
    }

    [Fact]
    public void Different_edition_numbers_never_merge()
    {
        var plan = Plan(Book(1, Ed(10, publisherId: 5, editionNumber: 1)), Book(2, Ed(20, publisherId: 5, editionNumber: 2)));

        Assert.Empty(plan.Merges);
    }

    [Fact]
    public void A_blank_edition_number_does_not_merge_with_a_set_one()
    {
        var plan = Plan(Book(1, Ed(10, publisherId: 5)), Book(2, Ed(20, publisherId: 5, editionNumber: 1)));

        Assert.Empty(plan.Merges);
    }

    [Fact]
    public void Equal_edition_numbers_merge()
    {
        var plan = Plan(Book(1, Ed(10, publisherId: 5, editionNumber: 2)), Book(2, Ed(20, date: D2019, editionNumber: 2)));

        Assert.Equal([(10, 20)], Merges(plan));
    }

    [Fact]
    public void A_report_match_with_different_edition_numbers_is_dismissed_after_merges_not_merged()
    {
        var plan = Plan(
            Book(1, Ed(10, publisherId: 5, date: D2019, editionNumber: 1)),
            Book(2, Ed(20, publisherId: 5, date: D2019, editionNumber: 2)));

        Assert.Empty(plan.Merges);
        Assert.Equal([(10, 20)], Dismissals(plan));
        Assert.Equal([(10, 20)], plan.DismissalsAfterMerges.Select(d => (d.WinnerEditionId, d.LoserEditionId)).ToArray());
    }

    [Fact]
    public void Merged_editions_are_not_dismissed_after_merges()
    {
        var plan = Plan(Book(1, Ed(10, publisherId: 5, date: D2019)), Book(2, Ed(20, publisherId: 5, date: D2019)));

        Assert.Equal([(10, 20)], Merges(plan));
        Assert.Empty(plan.DismissalsAfterMerges);
    }

    [Fact]
    public void Conflicting_publisher_does_not_merge()
    {
        var plan = Plan(Book(1, Ed(10, publisherId: 5)), Book(2, Ed(20, publisherId: 6)));

        Assert.Empty(plan.Merges);
    }

    [Fact]
    public void Conflicting_date_does_not_merge()
    {
        var plan = Plan(Book(1, Ed(10, date: D2019)), Book(2, Ed(20, date: D2020)));

        Assert.Empty(plan.Merges);
    }

    [Fact]
    public void Conflicting_isbn_does_not_merge()
    {
        var plan = Plan(Book(1, Ed(10, isbn: "9780000000001")), Book(2, Ed(20, isbn: "9780000000002")));

        Assert.Empty(plan.Merges);
    }

    [Fact]
    public void Blank_publisher_date_and_isbn_on_either_side_do_not_conflict()
    {
        var plan = Plan(
            Book(1, Ed(10, isbn: "9780000000001", publisherId: 5)),
            Book(2, Ed(20, date: D2019)));

        Assert.Equal([(10, 20)], Merges(plan));
    }

    [Fact]
    public void Whitespace_isbn_counts_as_blank()
    {
        var plan = Plan(Book(1, Ed(10, isbn: "9780000000001")), Book(2, Ed(20, isbn: "  ")));

        Assert.Equal([(10, 20)], Merges(plan));
    }

    // ─── one-to-one matching ──────────────────────────────────────────

    [Fact]
    public void Each_loser_edition_is_used_once()
    {
        var plan = Plan(
            Book(1, Ed(10), Ed(11)),
            Book(2, Ed(20)));

        Assert.Equal([(10, 20)], Merges(plan));
    }

    [Fact]
    public void Each_winner_edition_is_matched_once()
    {
        var plan = Plan(
            Book(1, Ed(10)),
            Book(2, Ed(20), Ed(21)));

        Assert.Equal([(10, 20)], Merges(plan));
    }

    [Fact]
    public void Exact_matches_claim_editions_before_loose_ones()
    {
        // Winner 10 (publisher 5) loosely matches loser 20 (no publisher) and comes
        // first, but winner 11 is loser 20's exact twin, so that pair is made first.
        var plan = Plan(
            Book(1, Ed(10, publisherId: 5), Ed(11)),
            Book(2, Ed(20)));

        Assert.Equal([(11, 20)], Merges(plan));
    }

    [Fact]
    public void Merges_are_in_a_deterministic_order_whatever_the_input_order()
    {
        var plan = Plan(
            Book(1, Ed(11, publisherId: 6), Ed(10, publisherId: 5)),
            Book(2, Ed(21, publisherId: 6), Ed(20, publisherId: 5)));

        Assert.Equal([(10, 20), (11, 21)], Merges(plan));
    }

    [Fact]
    public void Books_without_editions_plan_nothing()
    {
        var plan = Plan(Book(1), Book(2, Ed(20)));

        Assert.Empty(plan.Merges);
        Assert.Empty(plan.Dismissals);
    }

    // ─── dismissals ───────────────────────────────────────────────────

    [Fact]
    public void Dismissals_are_the_pairs_the_report_would_flag()
    {
        var plan = Plan(
            Book(1, Ed(10, publisherId: 5, date: D2019), Ed(11, publisherId: 6)),
            Book(2, Ed(20, publisherId: 5, date: D2019), Ed(21, publisherId: 6), Ed(22, publisherId: 7)));

        Assert.Equal([(10, 20), (11, 21)], Dismissals(plan));
    }

    [Fact]
    public void Editions_with_an_isbn_are_never_dismissed()
    {
        var plan = Plan(Book(1, Ed(10, isbn: "9780000000001")), Book(2, Ed(20)));

        Assert.Empty(plan.Dismissals);
    }

    [Fact]
    public void Same_printing_with_a_blank_field_is_merged_but_not_dismissed()
    {
        var plan = Plan(Book(1, Ed(10, publisherId: 5)), Book(2, Ed(20)));

        Assert.Equal([(10, 20)], Merges(plan));
        Assert.Empty(plan.Dismissals);
    }

    [Fact]
    public void Dismissals_are_not_one_to_one()
    {
        var plan = Plan(
            Book(1, Ed(10)),
            Book(2, Ed(20), Ed(21)));

        Assert.Equal([(10, 20), (10, 21)], Dismissals(plan));
    }

    [Fact]
    public void Dismissals_skip_pairs_of_different_format_publisher_or_date()
    {
        var plan = Plan(
            Book(1, Ed(10, publisherId: 5, date: D2019)),
            Book(2,
                Ed(20, format: BookFormat.TradePaperback, publisherId: 5, date: D2019),
                Ed(21, publisherId: 6, date: D2019),
                Ed(22, publisherId: 5, date: D2020)));

        Assert.Empty(plan.Dismissals);
    }

    // ─── the shared predicate ─────────────────────────────────────────

    [Fact]
    public void A_reported_duplicate_is_always_the_same_printing()
    {
        var a = Ed(1, publisherId: 5, date: D2019);
        var b = Ed(2, publisherId: 5, date: D2019);

        Assert.True(EditionPrintingMatch.IsReportedDuplicate(a, b));
        Assert.True(EditionPrintingMatch.IsSamePrinting(a, b));
    }
}
