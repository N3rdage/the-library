using BookTracker.Application.Books;
using BookTracker.Data.Models;
using Xunit;

namespace BookTracker.Tests;

// GetBookDetail carries each edition's photos, in their sort order.
[Trait("Category", TestCategories.Integration)]
public class GetBookDetailImagesTests
{
    private readonly TestDbContextFactory _factory = new();

    [Fact]
    public async Task ProjectsEachEditionsImages_inSortOrder()
    {
        int bookId;
        int copyId;
        await using (var db = _factory.CreateDbContext())
        {
            var copy = TestEditions.Copy();
            var edition = TestEditions.Edition(copies: [copy]);
            var bare = TestEditions.Edition(isbn: "9780000000002");
            var book = TestBooks.Book("Dune", editions: [edition, bare],
                works: [TestWorks.Work("Dune", Author.Create("Frank Herbert"))]);
            db.Books.Add(book);
            await db.SaveChangesAsync();

            var now = DateTime.UtcNow;
            edition.AddImage(EditionImageKind.Front, "https://covers.example/images/1/a.jpg", null, null, now);
            edition.AddImage(EditionImageKind.Inscription, "https://covers.example/images/1/b.jpg", "To Anne", copy.Id, now);
            await db.SaveChangesAsync();
            var ids = edition.Images.OrderBy(i => i.SortOrder).Select(i => i.Id).ToList();
            edition.ReorderImages([ids[1], ids[0]]);
            await db.SaveChangesAsync();
            bookId = book.Id;
            copyId = copy.Id;
        }

        var detail = await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(bookId));

        var withImages = detail!.Editions.Single(e => e.Images.Count > 0);
        Assert.Collection(withImages.Images,
            first =>
            {
                Assert.Equal(EditionImageKind.Inscription, first.Kind);
                Assert.Equal("To Anne", first.Caption);
                Assert.Equal(copyId, first.CopyId);
                Assert.Equal("https://covers.example/images/1/b.jpg", first.Url);
                Assert.Equal(0, first.SortOrder);
            },
            second =>
            {
                Assert.Equal(EditionImageKind.Front, second.Kind);
                Assert.Null(second.Caption);
                Assert.Null(second.CopyId);
                Assert.Equal(1, second.SortOrder);
            });
        Assert.Empty(detail.Editions.Single(e => e.Images.Count == 0).Images);
    }
}
