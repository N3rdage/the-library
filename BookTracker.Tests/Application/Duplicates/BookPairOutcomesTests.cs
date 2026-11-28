using BookTracker.Application.Books;
using BookTracker.Application.Duplicates;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests.Application.Duplicates;

// The dispatch sequences behind the /duplicates book-pair outcomes, run against
// a seeded pair with the real handlers: the book pair and its edition pairs must
// not come back in the report afterwards.
[Trait("Category", TestCategories.Integration)]
public class BookPairOutcomesTests
{
    private readonly TestDbContextFactory _factory = new();

    private Task<DuplicateReport> ReportAsync() =>
        new GetDuplicateReportHandler(_factory).HandleAsync(new GetDuplicateReport());

    // Two books on one shared work (the "captured twice" shape). Each holds a
    // paperback with no ISBN from the same publisher and date; the second book
    // also has a hardcover.
    private async Task<(int Winner, int Loser)> SeedPairAsync()
    {
        using var db = _factory.CreateDbContext();
        var author = Author.Create("J.R.R. Tolkien");
        var work = TestWorks.Work("The Hobbit", author);
        var publisher = new Publisher { Name = "Allen & Unwin" };
        var date = new DateOnly(1995, 1, 1);
        var winner = TestBooks.Book("The Hobbit", works: [work],
            editions: [TestEditions.Edition(format: BookFormat.TradePaperback, publisher: publisher, datePrinted: date,
                copies: [TestEditions.Copy(label: "reading copy")])]);
        var loser = TestBooks.Book("The Hobbit", works: [work],
            editions:
            [
                TestEditions.Edition(format: BookFormat.TradePaperback, publisher: publisher, datePrinted: date,
                    copies: [TestEditions.Copy(label: "signed"), TestEditions.RemovedCopy()]),
                TestEditions.Edition(format: BookFormat.Hardcover, copies: [TestEditions.Copy()])
            ]);
        db.Books.AddRange(winner, loser);
        await db.SaveChangesAsync();
        return (winner.Id, loser.Id);
    }

    private async Task<BookPairPlan> PlanAsync(int winnerId, int loserId)
    {
        var pair = Assert.Single((await ReportAsync()).Books);
        var winner = pair.Lower.Id == winnerId ? pair.Lower : pair.Higher;
        var loser = pair.Lower.Id == winnerId ? pair.Higher : pair.Lower;
        Assert.Equal(loserId, loser.Id);
        return BookPairPlan.For(winner, loser);
    }

    [Fact]
    public async Task The_pair_carries_each_books_editions_with_owned_copy_labels_only()
    {
        var (winnerId, loserId) = await SeedPairAsync();

        var pair = Assert.Single((await ReportAsync()).Books);

        var loser = pair.Lower.Id == loserId ? pair.Lower : pair.Higher;
        Assert.Equal(winnerId, (pair.Lower.Id == loserId ? pair.Higher : pair.Lower).Id);
        Assert.Equal(2, loser.Editions.Count);
        var paperback = Assert.Single(loser.Editions, e => e.Format == BookFormat.TradePaperback);
        Assert.Equal("Allen & Unwin", paperback.PublisherName);
        Assert.NotNull(paperback.PublisherId);
        Assert.Equal(["signed"], paperback.CopyLabels);
        var hardcover = Assert.Single(loser.Editions, e => e.Format == BookFormat.Hardcover);
        Assert.Single(hardcover.CopyLabels);
        Assert.Null(hardcover.CopyLabels[0]);
    }

    [Fact]
    public async Task Same_book_two_copies_merges_the_books_and_the_same_printing_editions()
    {
        var (winnerId, loserId) = await SeedPairAsync();
        var plan = await PlanAsync(winnerId, loserId);

        var merge = await new MergeBooksHandler(_factory).HandleAsync(new MergeBooks(winnerId, loserId));
        Assert.True(merge.Success);
        var editionMerges = new MergeEditionsHandler(_factory);
        foreach (var m in plan.Merges)
        {
            Assert.True((await editionMerges.HandleAsync(new MergeEditions(m.WinnerEditionId, m.LoserEditionId))).Success);
        }

        var report = await ReportAsync();
        Assert.Empty(report.Books);
        Assert.DoesNotContain(report.Editions, p => p.Dismissed is null);

        using var db = _factory.CreateDbContext();
        var editions = await db.Editions.Include(e => e.Copies).Where(e => e.BookId == winnerId).ToListAsync();
        Assert.Equal(2, editions.Count);
        var paperback = Assert.Single(editions, e => e.Format == BookFormat.TradePaperback);
        Assert.Equal(3, paperback.Copies.Count);
    }

    [Fact]
    public async Task Different_editions_merges_the_books_and_dismisses_the_pairs_the_report_would_flag()
    {
        var (winnerId, loserId) = await SeedPairAsync();
        var plan = await PlanAsync(winnerId, loserId);
        Assert.Single(plan.Dismissals);

        var merge = await new MergeBooksHandler(_factory).HandleAsync(new MergeBooks(winnerId, loserId));
        Assert.True(merge.Success);
        var dismiss = new DismissDuplicatePairHandler(_factory);
        foreach (var d in plan.Dismissals)
        {
            await dismiss.HandleAsync(new DismissDuplicatePair(
                DuplicateEntityType.Edition, d.WinnerEditionId, d.LoserEditionId, "Kept as different editions"));
        }

        var report = await ReportAsync();
        Assert.Empty(report.Books);
        var editionPair = Assert.Single(report.Editions);
        Assert.NotNull(editionPair.Dismissed);
        Assert.Equal("Kept as different editions", editionPair.Dismissed!.Note);

        using var db = _factory.CreateDbContext();
        Assert.Equal(3, await db.Editions.CountAsync(e => e.BookId == winnerId));
    }

    [Fact]
    public async Task Different_editions_without_the_dismissals_would_leave_an_active_edition_pair()
    {
        var (winnerId, loserId) = await SeedPairAsync();

        await new MergeBooksHandler(_factory).HandleAsync(new MergeBooks(winnerId, loserId));

        var pair = Assert.Single((await ReportAsync()).Editions);
        Assert.Null(pair.Dismissed);
    }

    [Fact]
    public async Task Captured_twice_deletes_the_other_book_and_the_pair_is_gone()
    {
        var (winnerId, loserId) = await SeedPairAsync();

        await new DeleteBookHandler(_factory).HandleAsync(new DeleteBook(loserId));

        var report = await ReportAsync();
        Assert.Empty(report.Books);
        Assert.Empty(report.Editions);
        using var db = _factory.CreateDbContext();
        Assert.NotNull(await db.Books.FirstOrDefaultAsync(b => b.Id == winnerId));
        Assert.Null(await db.Books.FirstOrDefaultAsync(b => b.Id == loserId));
    }
}
