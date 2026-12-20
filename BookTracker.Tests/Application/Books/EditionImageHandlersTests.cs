using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BookTracker.Tests;

// Integration tests for AddEditionImage / RemoveEditionImage /
// RelabelEditionImage / ReorderEditionImages, and the database's side of the
// images: cascade with the Edition, CopyId cleared when a Copy is deleted, and
// Book.UpdatedAt bumped on an image change.
[Trait("Category", TestCategories.Integration)]
public class EditionImageHandlersTests
{
    private readonly TestDbContextFactory _factory = new();

    // One book, one edition, two copies.
    private async Task<(int BookId, int EditionId, int CopyId, int OtherCopyId)> SeedAsync()
    {
        await using var db = _factory.CreateDbContext();
        var copy = TestEditions.Copy();
        var other = TestEditions.Copy(label: "signed");
        var edition = TestEditions.Edition(copies: [copy, other]);
        var book = TestBooks.Book("Dune", editions: [edition]);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return (book.Id, edition.Id, copy.Id, other.Id);
    }

    private Task<int> Add(int editionId, string url, int? copyId = null, string? caption = null,
        EditionImageKind kind = EditionImageKind.Front) =>
        new AddEditionImageHandler(_factory).HandleAsync(new AddEditionImage(editionId, kind, url, caption, copyId));

    private async Task<List<EditionImage>> ImagesAsync(int editionId)
    {
        await using var db = _factory.CreateDbContext();
        return await db.EditionImages.Where(i => i.EditionId == editionId).OrderBy(i => i.SortOrder).ToListAsync();
    }

    private async Task<DateTime> UpdatedAtAsync(int bookId)
    {
        await using var db = _factory.CreateDbContext();
        return (await db.Books.SingleAsync(b => b.Id == bookId)).UpdatedAt;
    }

    [Fact]
    public async Task AddEditionImage_persistsTheImage_atTheEnd()
    {
        var (_, editionId, copyId, _) = await SeedAsync();
        var first = await Add(editionId, "https://blob/front.jpg");

        var second = await Add(editionId, "https://blob/sig.jpg", copyId, "  Signed by the author  ", EditionImageKind.Inscription);

        var images = await ImagesAsync(editionId);
        Assert.Equal([first, second], images.Select(i => i.Id));
        var image = images[1];
        Assert.Equal(EditionImageKind.Inscription, image.Kind);
        Assert.Equal("Signed by the author", image.Caption);
        Assert.Equal(copyId, image.CopyId);
        Assert.Equal(1, image.SortOrder);
        Assert.Equal(DateTimeKind.Utc, image.AddedAt.Kind);
    }

    [Fact]
    public async Task AddEditionImage_missingEdition_throwsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => Add(424242, "https://blob/a.jpg"));
    }

    [Fact]
    public async Task AddEditionImage_copyOfAnotherEdition_throwsDomainRule()
    {
        var (_, editionId, _, _) = await SeedAsync();
        var (_, _, foreignCopyId, _) = await SeedAsync();

        await Assert.ThrowsAsync<DomainRuleException>(() => Add(editionId, "https://blob/a.jpg", foreignCopyId));
        Assert.Empty(await ImagesAsync(editionId));
    }

    [Fact]
    public async Task AddEditionImage_overTheLimit_throwsDomainRule()
    {
        var (_, editionId, _, _) = await SeedAsync();
        for (var i = 0; i < Edition.MaxImages; i++)
            await Add(editionId, $"https://blob/{i}.jpg");

        await Assert.ThrowsAsync<DomainRuleException>(() => Add(editionId, "https://blob/extra.jpg"));
        Assert.Equal(Edition.MaxImages, (await ImagesAsync(editionId)).Count);
    }

    [Fact]
    public async Task RemoveEditionImage_returnsTheUrl_andClosesTheGap()
    {
        var (_, editionId, _, _) = await SeedAsync();
        var a = await Add(editionId, "https://blob/a.jpg");
        var b = await Add(editionId, "https://blob/b.jpg");
        var c = await Add(editionId, "https://blob/c.jpg");

        var url = await new RemoveEditionImageHandler(_factory).HandleAsync(new RemoveEditionImage(editionId, b));

        Assert.Equal("https://blob/b.jpg", url);
        var images = await ImagesAsync(editionId);
        Assert.Equal([a, c], images.Select(i => i.Id));
        Assert.Equal([0, 1], images.Select(i => i.SortOrder));
    }

    [Fact]
    public async Task RemoveEditionImage_returnsNull_whenTheUrlIsTheEditionsCover()
    {
        var (_, editionId, _, _) = await SeedAsync();
        var a = await Add(editionId, "https://blob/a.jpg");
        await new UseEditionImageAsCoverHandler(_factory).HandleAsync(new UseEditionImageAsCover(editionId, a));

        var url = await new RemoveEditionImageHandler(_factory).HandleAsync(new RemoveEditionImage(editionId, a));

        Assert.Null(url);
        Assert.Empty(await ImagesAsync(editionId));
    }

    [Fact]
    public async Task RemoveEditionImage_returnsNull_whenTheUrlIsABooksDefaultCover()
    {
        var (bookId, editionId, _, _) = await SeedAsync();
        var a = await Add(editionId, "https://blob/a.jpg");
        await using (var db = _factory.CreateDbContext())
        {
            var book = await db.Books.SingleAsync(b => b.Id == bookId);
            book.SetCover("https://blob/a.jpg");
            await db.SaveChangesAsync();
        }

        var url = await new RemoveEditionImageHandler(_factory).HandleAsync(new RemoveEditionImage(editionId, a));

        Assert.Null(url);
    }

    [Fact]
    public async Task UseEditionImageAsCover_setsTheCoverAsUserSupplied_andKeepsTheImage()
    {
        var (_, editionId, _, _) = await SeedAsync();
        await Add(editionId, "https://blob/a.jpg");
        var b = await Add(editionId, "https://blob/b.jpg");

        await new UseEditionImageAsCoverHandler(_factory).HandleAsync(new UseEditionImageAsCover(editionId, b));

        await using var db = _factory.CreateDbContext();
        var edition = await db.Editions.SingleAsync(e => e.Id == editionId);
        Assert.Equal("https://blob/b.jpg", edition.CoverUrl);
        Assert.True(edition.IsUserSupplied);
        Assert.Equal(2, (await ImagesAsync(editionId)).Count);
    }

    [Fact]
    public async Task UseEditionImageAsCover_missingImageOrEdition_throwsNotFound()
    {
        var (_, editionId, _, _) = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            new UseEditionImageAsCoverHandler(_factory).HandleAsync(new UseEditionImageAsCover(editionId, 424242)));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new UseEditionImageAsCoverHandler(_factory).HandleAsync(new UseEditionImageAsCover(424242, 1)));
    }

    [Fact]
    public async Task RemoveEditionImage_missingImage_throwsNotFound()
    {
        var (_, editionId, _, _) = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            new RemoveEditionImageHandler(_factory).HandleAsync(new RemoveEditionImage(editionId, 424242)));
    }

    [Fact]
    public async Task RelabelEditionImage_persistsKindCaptionAndCopy()
    {
        var (_, editionId, _, otherCopyId) = await SeedAsync();
        var id = await Add(editionId, "https://blob/a.jpg");

        await new RelabelEditionImageHandler(_factory).HandleAsync(
            new RelabelEditionImage(editionId, id, EditionImageKind.Plate, " Plate 3 ", otherCopyId));

        var image = Assert.Single(await ImagesAsync(editionId));
        Assert.Equal(EditionImageKind.Plate, image.Kind);
        Assert.Equal("Plate 3", image.Caption);
        Assert.Equal(otherCopyId, image.CopyId);
    }

    [Fact]
    public async Task RelabelEditionImage_missingImage_throwsNotFound()
    {
        var (_, editionId, _, _) = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => new RelabelEditionImageHandler(_factory).HandleAsync(
            new RelabelEditionImage(editionId, 424242, EditionImageKind.Back, null, null)));
    }

    [Fact]
    public async Task ReorderEditionImages_persistsTheOrder()
    {
        var (_, editionId, _, _) = await SeedAsync();
        var a = await Add(editionId, "https://blob/a.jpg");
        var b = await Add(editionId, "https://blob/b.jpg");
        var c = await Add(editionId, "https://blob/c.jpg");

        await new ReorderEditionImagesHandler(_factory).HandleAsync(new ReorderEditionImages(editionId, [c, a, b]));

        Assert.Equal([c, a, b], (await ImagesAsync(editionId)).Select(i => i.Id));
    }

    [Fact]
    public async Task ReorderEditionImages_notAPermutation_throwsDomainRule()
    {
        var (_, editionId, _, _) = await SeedAsync();
        var a = await Add(editionId, "https://blob/a.jpg");
        await Add(editionId, "https://blob/b.jpg");

        await Assert.ThrowsAsync<DomainRuleException>(() =>
            new ReorderEditionImagesHandler(_factory).HandleAsync(new ReorderEditionImages(editionId, [a])));
    }

    [Fact]
    public async Task ReorderEditionImages_missingEdition_throwsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new ReorderEditionImagesHandler(_factory).HandleAsync(new ReorderEditionImages(424242, [])));
    }

    [Fact]
    public async Task DeletingTheEdition_inTheDatabase_deletesItsImages()
    {
        var (_, editionId, copyId, _) = await SeedAsync();
        await Add(editionId, "https://blob/a.jpg");
        await Add(editionId, "https://blob/b.jpg", copyId);

        // Straight to SQL, so the database's cascade does the work (no tracked graph).
        await using (var db = _factory.CreateDbContext())
            await db.Editions.Where(e => e.Id == editionId).ExecuteDeleteAsync();

        Assert.Empty(await ImagesAsync(editionId));
    }

    [Fact]
    public async Task DeleteCopy_clearsCopyIdOnItsImages_andKeepsThem()
    {
        var (bookId, editionId, copyId, otherCopyId) = await SeedAsync();
        var ofDeleted = await Add(editionId, "https://blob/a.jpg", copyId);
        var ofKept = await Add(editionId, "https://blob/b.jpg", otherCopyId);

        await new DeleteCopyHandler(_factory).HandleAsync(new DeleteCopy(bookId, copyId));

        var images = await ImagesAsync(editionId);
        Assert.Null(images.Single(i => i.Id == ofDeleted).CopyId);
        Assert.Equal(otherCopyId, images.Single(i => i.Id == ofKept).CopyId);
    }

    [Fact]
    public async Task DeleteCopy_lastCopy_dropsTheEditionAndItsImages()
    {
        var (bookId, editionId, copyId, otherCopyId) = await SeedAsync();
        await Add(editionId, "https://blob/a.jpg", copyId);
        await new DeleteCopyHandler(_factory).HandleAsync(new DeleteCopy(bookId, otherCopyId));

        await new DeleteCopyHandler(_factory).HandleAsync(new DeleteCopy(bookId, copyId));

        Assert.Empty(await ImagesAsync(editionId));
    }

    [Fact]
    public async Task DeleteBook_withAnImageOfACopy_tombstonesTheBook_andDropsTheImages()
    {
        var (bookId, editionId, copyId, _) = await SeedAsync();
        await Add(editionId, "https://blob/a.jpg", copyId);
        await Add(editionId, "https://blob/b.jpg");

        await new DeleteBookHandler(_factory).HandleAsync(new DeleteBook(bookId));

        await using var db = _factory.CreateDbContext();
        Assert.NotNull((await db.Books.IgnoreQueryFilters().SingleAsync(b => b.Id == bookId)).DeletedAt);
        Assert.Empty(await ImagesAsync(editionId));
    }

    [Fact]
    public async Task DeleteSeries_withDeleteBooks_andAnImageOfACopy_tombstonesTheBook_andDropsTheImages()
    {
        int seriesId, bookId, editionId;
        await using (var db = _factory.CreateDbContext())
        {
            var series = TestSeries.Series("Dune Chronicles");
            var copy = TestEditions.Copy();
            var edition = TestEditions.Edition(copies: [copy]);
            var book = TestBooks.Book("Dune", series: series, seriesOrder: 1, editions: [edition]);
            db.Books.Add(book);
            await db.SaveChangesAsync();
            (seriesId, bookId, editionId) = (series.Id, book.Id, edition.Id);
            await Add(editionId, "https://blob/a.jpg", copy.Id);
        }

        await new BookTracker.Application.Series.DeleteSeriesHandler(_factory).HandleAsync(
            new BookTracker.Application.Series.DeleteSeries(seriesId, DeleteBooks: true));

        await using var check = _factory.CreateDbContext();
        Assert.NotNull((await check.Books.IgnoreQueryFilters().SingleAsync(b => b.Id == bookId)).DeletedAt);
        Assert.Empty(await ImagesAsync(editionId));
    }

    [Fact]
    public async Task EachImageCommand_bumpsBookUpdatedAt()
    {
        var (bookId, editionId, _, _) = await SeedAsync();
        var commands = new List<Func<Task>>();
        int a = 0, b = 0;
        commands.Add(async () => a = await Add(editionId, "https://blob/a.jpg"));
        commands.Add(async () => b = await Add(editionId, "https://blob/b.jpg"));
        commands.Add(() => new RelabelEditionImageHandler(_factory).HandleAsync(
            new RelabelEditionImage(editionId, a, EditionImageKind.Back, "back", null)));
        commands.Add(() => new ReorderEditionImagesHandler(_factory).HandleAsync(
            new ReorderEditionImages(editionId, [b, a])));
        commands.Add(() => new RemoveEditionImageHandler(_factory).HandleAsync(
            new RemoveEditionImage(editionId, a)));

        foreach (var command in commands)
        {
            var before = await UpdatedAtAsync(bookId);
            // Keeps each save off the previous one's clock tick (datetime2 is 100ns).
            await Task.Delay(TimeSpan.FromMilliseconds(20));

            await command();

            var after = await UpdatedAtAsync(bookId);
            Assert.True(after > before, $"Expected UpdatedAt to bump. before={before:O}, after={after:O}");
        }
    }
}
