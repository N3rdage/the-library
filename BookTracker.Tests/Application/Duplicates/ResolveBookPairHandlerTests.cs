using BookTracker.Application;
using BookTracker.Application.Duplicates;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests.Application.Duplicates;

[Trait("Category", TestCategories.Integration)]
public class ResolveBookPairHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private Task<BookPairOutcomes> OutcomesAsync(int idA, int idB) =>
        new GetBookPairOutcomesHandler(_factory).HandleAsync(new GetBookPairOutcomes(idA, idB));

    private Task<BookPairResolution> ResolveAsync(int idA, int idB, BookPairOutcome outcome, int survivorId) =>
        new ResolveBookPairHandler(_factory, TestDispatcher.For(_factory))
            .HandleAsync(new ResolveBookPair(idA, idB, outcome, survivorId));

    [Fact]
    public async Task Outcomes_describe_the_four_outcomes_for_each_book_as_survivor()
    {
        var (a, b) = await SeedPairAsync();

        var result = await OutcomesAsync(a, b);

        Assert.Equal(8, result.Descriptions.Count);
        foreach (var survivor in new[] { a, b })
        {
            var forSurvivor = result.Descriptions.Where(d => d.SurvivorId == survivor).ToList();
            Assert.Equal(
                Enum.GetValues<BookPairOutcome>().OrderBy(o => o),
                forSurvivor.Select(d => d.Outcome).OrderBy(o => o));
            Assert.All(forSurvivor, d => Assert.False(string.IsNullOrWhiteSpace(d.Description)));
        }
    }

    [Fact]
    public async Task Outcomes_for_a_soft_deleted_book_are_not_found()
    {
        var (a, b) = await SeedPairAsync(deletedSecond: true);

        await Assert.ThrowsAsync<NotFoundException>(() => OutcomesAsync(a, b));
    }

    [Fact]
    public async Task Outcomes_for_a_book_removed_from_the_collection_are_not_found()
    {
        var (a, b) = await SeedPairAsync(removedSecond: true);

        await Assert.ThrowsAsync<NotFoundException>(() => OutcomesAsync(a, b));
    }

    [Fact]
    public async Task Outcomes_for_a_book_that_does_not_exist_are_not_found()
    {
        var (a, _) = await SeedPairAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => OutcomesAsync(a, a + 1000));
    }

    [Fact]
    public async Task Resolving_a_pair_with_a_soft_deleted_book_is_not_found()
    {
        var (a, b) = await SeedPairAsync(deletedSecond: true);

        await Assert.ThrowsAsync<NotFoundException>(() => ResolveAsync(a, b, BookPairOutcome.NotSameBook, a));
    }

    [Fact]
    public async Task NotSameBook_dismisses_the_pair_and_keeps_both_books()
    {
        var (a, b) = await SeedPairAsync();

        var result = await ResolveAsync(a, b, BookPairOutcome.NotSameBook, a);

        Assert.True(result.Success);
        using var db = _factory.CreateDbContext();
        var ignored = Assert.Single(db.IgnoredDuplicates);
        Assert.Equal(DuplicateEntityType.Book, ignored.EntityType);
        Assert.Equal(Math.Min(a, b), ignored.LowerId);
        Assert.Equal(Math.Max(a, b), ignored.HigherId);
        Assert.Equal(2, await db.Books.CountAsync(x => x.Id == a || x.Id == b));
    }

    [Fact]
    public async Task CapturedTwice_deletes_the_other_book_and_keeps_the_survivor()
    {
        var (a, b) = await SeedPairAsync();

        var result = await ResolveAsync(a, b, BookPairOutcome.CapturedTwice, a);

        Assert.True(result.Success);
        Assert.True(result.Changed);
        using var db = _factory.CreateDbContext();
        Assert.NotNull(await db.Books.SingleOrDefaultAsync(x => x.Id == a));
        Assert.Null(await db.Books.SingleOrDefaultAsync(x => x.Id == b));
        var tombstone = await db.Books.IgnoreQueryFilters().SingleAsync(x => x.Id == b);
        Assert.NotNull(tombstone.DeletedAt);
    }

    [Fact]
    public async Task A_survivor_outside_the_pair_is_refused()
    {
        var (a, b) = await SeedPairAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => ResolveAsync(a, b, BookPairOutcome.NotSameBook, a + b + 1000));
    }

    private async Task<(int First, int Second)> SeedPairAsync(bool deletedSecond = false, bool removedSecond = false)
    {
        using var db = _factory.CreateDbContext();
        var author = Author.Create("J.R.R. Tolkien");
        var first = TestBooks.Book("The Hobbit", works: [TestWorks.Work("The Hobbit", author)]);
        var second = TestBooks.Book(
            "Hobbit",
            works: [TestWorks.Work("Hobbit", author)],
            editions: removedSecond
                ? [TestEditions.Edition(copies: [TestEditions.RemovedCopy()])]
                : null,
            deletedAt: deletedSecond ? DateTime.UtcNow : null);
        db.Books.AddRange(first, second);
        await db.SaveChangesAsync();
        return (first.Id, second.Id);
    }
}
