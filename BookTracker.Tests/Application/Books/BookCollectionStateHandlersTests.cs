using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BookTracker.Tests;

// Integration tests for SetBookCollectionState, GetCollectionRecon and the
// state on GetBookDetail.
[Trait("Category", TestCategories.Integration)]
public class BookCollectionStateHandlersTests
{
    private readonly TestDbContextFactory _factory = new();

    private async Task<int> SeedAsync(
        string title, BookCollectionState state = BookCollectionState.NothingSaid,
        string? coverUrl = null, params Work[] works)
    {
        await using var db = _factory.CreateDbContext();
        var book = TestBooks.Book(title, coverUrl: coverUrl, collectionState: state,
            works: works.Length == 0 ? [TestWorks.Work(title, Author.Create($"{title} Author"))] : works);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return book.Id;
    }

    private Task Set(int bookId, BookCollectionState state) =>
        new SetBookCollectionStateHandler(_factory).HandleAsync(new SetBookCollectionState(bookId, state));

    private Task<CollectionReconResult> Recon(BookCollectionState? state = null) =>
        new GetCollectionReconHandler(_factory).HandleAsync(new GetCollectionRecon(state));

    private async Task<BookCollectionState> StateAsync(int bookId)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Books.Where(b => b.Id == bookId).Select(b => b.CollectionState).SingleAsync();
    }

    [Theory]
    [InlineData(BookCollectionState.NotVerified)]
    [InlineData(BookCollectionState.Verified)]
    [InlineData(BookCollectionState.NotACollection)]
    public async Task SetBookCollectionState_persistsTheChoice(BookCollectionState choice)
    {
        var id = await SeedAsync("Dune", BookCollectionState.Suspected);

        await Set(id, choice);

        Assert.Equal(choice, await StateAsync(id));
    }

    [Theory]
    [InlineData(BookCollectionState.NothingSaid)]
    [InlineData(BookCollectionState.Suspected)]
    public async Task SetBookCollectionState_notAChoice_throwsDomainRule_andLeavesState(BookCollectionState state)
    {
        var id = await SeedAsync("Dune", BookCollectionState.Verified);

        await Assert.ThrowsAsync<DomainRuleException>(() => Set(id, state));

        Assert.Equal(BookCollectionState.Verified, await StateAsync(id));
    }

    [Fact]
    public async Task SetBookCollectionState_missingBook_throwsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => Set(424242, BookCollectionState.Verified));
    }

    [Fact]
    public async Task GetCollectionRecon_listsSuspectedAndNotVerified_byTitle_withCounts()
    {
        var gaiman = Author.Create("Neil Gaiman");
        var pratchett = Author.Create("Terry Pratchett");
        var anthology = await SeedAsync("Zebra Stories", BookCollectionState.NotVerified, "https://covers.example/z.jpg",
            TestWorks.Work("One", gaiman), TestWorks.Work("Two", pratchett));
        var suspected = await SeedAsync("Alpha", BookCollectionState.Suspected);
        await SeedAsync("Verified One", BookCollectionState.Verified);
        await SeedAsync("Not One", BookCollectionState.NotACollection);
        await SeedAsync("Plain");

        var result = await Recon();

        Assert.Equal([suspected, anthology], result.Books.Select(b => b.Id));
        Assert.Equal(1, result.SuspectedCount);
        Assert.Equal(1, result.NotVerifiedCount);

        var row = result.Books[1];
        Assert.Equal("Zebra Stories", row.Title);
        Assert.Equal("Various authors (2)", row.AuthorName);
        Assert.Equal("https://covers.example/z.jpg", row.CoverUrl);
        Assert.Equal(2, row.WorkCount);
        Assert.Equal(BookCollectionState.NotVerified, row.State);
        Assert.Equal("Alpha Author", result.Books[0].AuthorName);
        Assert.Equal(BookCollectionState.Suspected, result.Books[0].State);
    }

    [Fact]
    public async Task GetCollectionRecon_filter_narrowsRows_butCountsCoverBoth()
    {
        await SeedAsync("Alpha", BookCollectionState.Suspected);
        await SeedAsync("Beta", BookCollectionState.NotVerified);
        await SeedAsync("Gamma", BookCollectionState.NotVerified);

        var result = await Recon(BookCollectionState.NotVerified);

        Assert.Equal(["Beta", "Gamma"], result.Books.Select(b => b.Title));
        Assert.Equal(1, result.SuspectedCount);
        Assert.Equal(2, result.NotVerifiedCount);
    }

    [Fact]
    public async Task GetCollectionRecon_leavesOutSoftDeletedBooks()
    {
        await using (var db = _factory.CreateDbContext())
        {
            db.Books.Add(TestBooks.Book("Gone", collectionState: BookCollectionState.Suspected, deletedAt: DateTime.UtcNow));
            await db.SaveChangesAsync();
        }

        var result = await Recon();

        Assert.Empty(result.Books);
        Assert.Equal(0, result.SuspectedCount);
    }

    [Fact]
    public async Task GetCollectionRecon_leavesOutBooksRemovedFromTheCollection()
    {
        await using (var db = _factory.CreateDbContext())
        {
            var copy = TestEditions.Copy();
            copy.RemoveFromCollection(CopyDisposition.Donated, new DateOnly(2026, 11, 20), null);
            db.Books.Add(TestBooks.Book("Removed", collectionState: BookCollectionState.NotVerified,
                editions: [TestEditions.Edition(copies: [copy])]));
            await db.SaveChangesAsync();
        }
        await SeedAsync("Kept", BookCollectionState.NotVerified);

        var result = await Recon();

        Assert.Equal(["Kept"], result.Books.Select(b => b.Title));
        Assert.Equal(1, result.NotVerifiedCount);
    }

    [Fact]
    public async Task GetCollectionRecon_filterOutsideTheList_throws()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Recon(BookCollectionState.Verified));
    }

    [Fact]
    public async Task GetBookDetail_carriesTheCollectionState()
    {
        var id = await SeedAsync("Dune", BookCollectionState.Verified);

        var detail = await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(id));

        Assert.Equal(BookCollectionState.Verified, detail!.CollectionState);
    }
}
