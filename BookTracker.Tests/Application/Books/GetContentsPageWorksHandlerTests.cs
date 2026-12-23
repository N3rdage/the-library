using BookTracker.Application.Books;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BookTracker.Tests;

// Integration tests for GetContentsPageWorks.
[Trait("Category", TestCategories.Integration)]
public class GetContentsPageWorksHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private Task<ContentsPageWorks?> Works(int bookId) =>
        new GetContentsPageWorksHandler(_factory).HandleAsync(new GetContentsPageWorks(bookId));

    [Fact]
    public async Task AnUnknownBook_isNull()
    {
        Assert.Null(await Works(424242));
    }

    [Fact]
    public async Task TheBooksWorks_comeInTheBooksOrder_andTheRestAreTheLibrarys()
    {
        var fenwick = Author.Create("Ada Fenwick");
        var book = TestBooks.Book("Tales of Marrow Bay", works:
        [
            TestWorks.Work("First Tide", fenwick),
            TestWorks.Work("Second Tide", fenwick),
            TestWorks.Work("Third Tide", fenwick),
        ]);
        var other = TestBooks.Book("Glass Weather", works: [TestWorks.Work("Glass Weather", Author.Create("Ines Okafor"))]);
        await using (var db = _factory.CreateDbContext())
        {
            db.Books.AddRange(book, other);
            await db.SaveChangesAsync();

            var links = await db.Set<BookWork>().Include(bw => bw.Work).Where(bw => bw.BookId == book.Id).ToListAsync();
            links.Single(bw => bw.Work.Title == "Third Tide").Order = 0;
            links.Single(bw => bw.Work.Title == "First Tide").Order = 1;
            links.Single(bw => bw.Work.Title == "Second Tide").Order = 2;
            await db.SaveChangesAsync();
        }

        var result = await Works(book.Id);

        Assert.NotNull(result);
        Assert.Equal(["Third Tide", "First Tide", "Second Tide"], result.BookWorks.Select(w => w.Title));
        Assert.All(result.BookWorks, w => Assert.Equal("Ada Fenwick", w.Author));
        var library = Assert.Single(result.LibraryWorks);
        Assert.Equal("Glass Weather", library.Title);
        Assert.Equal("Ines Okafor", library.Author);
    }

    [Fact]
    public async Task TheAuthor_isTheFirstAuthorByOrder_neverAnEditor()
    {
        var work = TestWorks.Work("Lantern Songs", authorships:
        [
            TestWorks.Authorship(Author.Create("Mara Quill"), order: 0, role: AuthorRole.Editor),
            TestWorks.Authorship(Author.Create("Second Writer"), order: 2),
            TestWorks.Authorship(Author.Create("First Writer"), order: 1),
        ]);
        var editedOnly = TestWorks.Work("Edited Only", authorships:
            [TestWorks.Authorship(Author.Create("Only Editor"), role: AuthorRole.Editor)]);
        var book = TestBooks.Book("Lantern Songs", works: [work, editedOnly]);
        await using (var db = _factory.CreateDbContext())
        {
            db.Books.Add(book);
            await db.SaveChangesAsync();
        }

        var result = await Works(book.Id);

        Assert.NotNull(result);
        Assert.Equal("First Writer", result.BookWorks.Single(w => w.Title == "Lantern Songs").Author);
        Assert.Null(result.BookWorks.Single(w => w.Title == "Edited Only").Author);
    }
}
