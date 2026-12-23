using BookTracker.Application.Books;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BookTracker.Tests;

// Integration tests for GetCollectionFlagCandidates and FlagSuspectedCollections.
[Trait("Category", TestCategories.Integration)]
public class CollectionFlagHandlersTests
{
    private readonly TestDbContextFactory _factory = new();

    private async Task<int> SeedAsync(
        string title,
        BookCollectionState state = BookCollectionState.NothingSaid,
        BookStatus status = BookStatus.Unread,
        IEnumerable<Work>? works = null,
        IEnumerable<Edition>? editions = null,
        Series? series = null)
    {
        await using var db = _factory.CreateDbContext();
        var book = TestBooks.Book(title, status: status, collectionState: state, series: series,
            editions: editions,
            works: works ?? [TestWorks.Work(title, Author.Create($"{title} Author"))]);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return book.Id;
    }

    private Task<CollectionFlagCandidates> Candidates(int? afterId = null, int limit = 50) =>
        new GetCollectionFlagCandidatesHandler(_factory)
            .HandleAsync(new GetCollectionFlagCandidates(afterId, limit));

    private Task<int> Flag(params int[] ids) =>
        new FlagSuspectedCollectionsHandler(_factory).HandleAsync(new FlagSuspectedCollections(ids));

    private async Task<BookCollectionState> StateAsync(int bookId)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Books.Where(b => b.Id == bookId).Select(b => b.CollectionState).SingleAsync();
    }

    [Fact]
    public async Task Candidates_carryTheWorksFacts()
    {
        var king = Author.Create("Stephen King");
        var straub = Author.Create("Peter Straub");
        var id = await SeedAsync("The Talisman", series: Series.Create("Talisman", null, SeriesType.Series, null, null),
            works: [TestWorks.Work("The Talisman", subtitle: "A Novel", firstPublishedDate: new DateOnly(1984, 11, 8),
                authorships: [TestWorks.Authorship(straub, order: 1), TestWorks.Authorship(king, order: 0)])]);

        var result = await Candidates();

        var row = Assert.Single(result.Books);
        Assert.Equal(id, row.Id);
        Assert.Equal("The Talisman", row.Title);
        Assert.Equal("A Novel", row.Subtitle);
        Assert.Equal("Stephen King, Peter Straub", row.Author);
        Assert.Equal(1984, row.FirstPublishedYear);
        Assert.Equal("Talisman", row.SeriesName);
        Assert.False(result.HasMore);
    }

    [Fact]
    public async Task Candidates_leaveOutBooksThatAreNotWorthAsking()
    {
        var kept = await SeedAsync("Kept");
        await SeedAsync("Two works", works:
            [TestWorks.Work("One", Author.Create("A")), TestWorks.Work("Two", Author.Create("B"))]);
        await SeedAsync("Suspected", BookCollectionState.Suspected);
        await SeedAsync("Not verified", BookCollectionState.NotVerified);
        await SeedAsync("Not one", BookCollectionState.NotACollection);
        await SeedAsync("Reference", status: BookStatus.Reference);
        await using (var db = _factory.CreateDbContext())
        {
            var encyclopedias = Genre.Create("Encyclopedias");
            db.Genres.Add(encyclopedias);
            await db.SaveChangesAsync();
            db.Books.Add(TestBooks.Book("Britannica", works: [TestWorks.Work("Britannica", Author.Create("Many"), genres: [encyclopedias])]));
            await db.SaveChangesAsync();
        }
        await SeedAsync("Comic", works: [TestWorks.Work("Comic",
            authorships: [TestWorks.Authorship(Author.Create("Writer")), TestWorks.Authorship(Author.Create("Artist"), 1, AuthorRole.Illustrator)])]);
        await SeedAsync("Removed", editions: [TestEditions.Edition(copies: [TestEditions.RemovedCopy()])]);

        var result = await Candidates();

        Assert.Equal([kept], result.Books.Select(b => b.Id));
    }

    [Fact]
    public async Task Candidates_pageByIdAfterTheGivenId_andReportHasMore()
    {
        var first = await SeedAsync("First");
        var second = await SeedAsync("Second");
        var third = await SeedAsync("Third");

        var page1 = await Candidates(limit: 2);
        var page2 = await Candidates(afterId: page1.Books[^1].Id, limit: 2);

        Assert.Equal([first, second], page1.Books.Select(b => b.Id));
        Assert.True(page1.HasMore);
        Assert.Equal([third], page2.Books.Select(b => b.Id));
        Assert.False(page2.HasMore);
    }

    [Fact]
    public async Task Candidates_noneLeft_isEmptyWithoutMore()
    {
        var result = await Candidates(afterId: 1000);

        Assert.Empty(result.Books);
        Assert.False(result.HasMore);
    }

    [Fact]
    public async Task Flag_movesOnlyNothingSaidBooks_andCountsThem()
    {
        var fresh = await SeedAsync("Fresh");
        var verified = await SeedAsync("Verified", BookCollectionState.Verified);
        var notOne = await SeedAsync("Not one", BookCollectionState.NotACollection);
        var already = await SeedAsync("Already", BookCollectionState.Suspected);

        var moved = await Flag(fresh, verified, notOne, already, 424242);

        Assert.Equal(1, moved);
        Assert.Equal(BookCollectionState.Suspected, await StateAsync(fresh));
        Assert.Equal(BookCollectionState.Verified, await StateAsync(verified));
        Assert.Equal(BookCollectionState.NotACollection, await StateAsync(notOne));
        Assert.Equal(BookCollectionState.Suspected, await StateAsync(already));
    }
}
