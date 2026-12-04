using BookTracker.Application.Books;
using BookTracker.Data.Models;
using Xunit;

namespace BookTracker.Tests;

// GetBookDetail carries the book's own synopsis and each work's, with their
// sources, and null (never an empty text) where there is none.
[Trait("Category", TestCategories.Integration)]
public class GetBookDetailSynopsisTests
{
    private readonly TestDbContextFactory _factory = new();

    [Fact]
    public async Task ProjectsBookAndWorkSynopses_withTheirSources()
    {
        int bookId;
        await using (var db = _factory.CreateDbContext())
        {
            var withText = TestWorks.Work("The Mist", Author.Create("Stephen King"));
            withText.SetSynopsis("Fog.\n\nThings in it.", SynopsisSource.OpenLibrary);
            var without = TestWorks.Work("The Raft", Author.Create("King"));
            var book = TestBooks.Book("Skeleton Crew", works: [withText, without]);
            book.SetSynopsis("Stories.", SynopsisSource.Manual);
            db.Books.Add(book);
            await db.SaveChangesAsync();
            bookId = book.Id;
        }

        var detail = await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(bookId));

        Assert.Equal(new SynopsisDetail("Stories.", SynopsisSource.Manual), detail!.Synopsis);
        Assert.Equal(new SynopsisDetail("Fog.\n\nThings in it.", SynopsisSource.OpenLibrary),
            detail.Works.Single(w => w.Title == "The Mist").Synopsis);
        Assert.Null(detail.Works.Single(w => w.Title == "The Raft").Synopsis);
    }

    [Fact]
    public async Task BookWithoutSynopsis_projectsNull()
    {
        int bookId;
        await using (var db = _factory.CreateDbContext())
        {
            var book = TestBooks.Book("Dune", works: [TestWorks.Work("Dune", Author.Create("Frank Herbert"))]);
            db.Books.Add(book);
            await db.SaveChangesAsync();
            bookId = book.Id;
        }

        var detail = await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(bookId));

        Assert.Null(detail!.Synopsis);
        Assert.Null(Assert.Single(detail.Works).Synopsis);
    }

    [Fact]
    public async Task SoftDeletedOrMissingBook_returnsNull()
    {
        int bookId;
        await using (var db = _factory.CreateDbContext())
        {
            var book = TestBooks.Book("Gone", deletedAt: DateTime.UtcNow,
                works: [TestWorks.Work("Gone", Author.Create("Nobody"))]);
            db.Books.Add(book);
            await db.SaveChangesAsync();
            bookId = book.Id;
        }

        Assert.Null(await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(bookId)));
        Assert.Null(await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(bookId + 1000)));
    }
}
