using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Series;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests;

// Integration tests for finding a placeholder volume ("Add a set" books with no
// ISBN) and filling it in from the Add page.
[Trait("Category", TestCategories.Integration)]
public class PlaceholderVolumeHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private async Task<int> AddSetAsync(string name, string range = "1-3")
    {
        var result = await new AddBookSetHandler(_factory).HandleAsync(new AddBookSet(
            null, name, SeriesType.Series, null, [new ContributorInput("Phv Placeholder Author", AuthorRole.Author)],
            "Phv Press", BookFormat.Hardcover, BookCondition.Good, null, BookCategory.Fiction, range));
        return result.SeriesId;
    }

    private async Task<int> BookIdAsync(int seriesId, int order)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Books.Where(b => b.SeriesId == seriesId && b.SeriesOrder == order).Select(b => b.Id).SingleAsync();
    }

    private Task<PlaceholderVolume?> FindAsync(int seriesId, int order) =>
        new FindPlaceholderVolumeHandler(_factory).HandleAsync(new FindPlaceholderVolume(seriesId, order));

    private static FillPlaceholderVolume Fill(int bookId, string isbn = "9780000000011") => new(
        bookId, "Phv Real Title", null, "A subtitle", ["Phv Real Author"],
        [new ContributorInput("Phv Editor", AuthorRole.Editor)],
        isbn, BookFormat.TradePaperback, new DateOnly(1999, 5, 1), DatePrecision.Month, "Phv Real Press",
        "https://example.com/phv.jpg", null);

    [Fact]
    public async Task Find_aSetsPlaceholder_returnsItsBook()
    {
        var seriesId = await AddSetAsync("Phv Find Set");
        var bookId = await BookIdAsync(seriesId, 2);

        var found = await FindAsync(seriesId, 2);

        Assert.Equal(new PlaceholderVolume(bookId, "Phv Find Set, Volume 2", 2), found);
        Assert.Null(await FindAsync(seriesId, 9));
    }

    [Fact]
    public async Task Find_anOrderWhoseEditionHasAnIsbn_isNull()
    {
        var seriesId = await AddSetAsync("Phv Isbn Set");
        await using (var db = _factory.CreateDbContext())
        {
            var edition = await db.Editions.SingleAsync(e => e.Book.SeriesId == seriesId && e.Book.SeriesOrder == 1);
            edition.UpdateDetails("9780000000028", BookFormat.Hardcover, null, DatePrecision.Day, null, null);
            await db.SaveChangesAsync();
        }

        Assert.Null(await FindAsync(seriesId, 1));
        Assert.NotNull(await FindAsync(seriesId, 2));
    }

    [Fact]
    public async Task Find_aBookWhoseWorkIsShared_isNull()
    {
        var seriesId = await AddSetAsync("Phv Shared Set");
        await using (var db = _factory.CreateDbContext())
        {
            var work = await db.Works.SingleAsync(w => w.Books.Any(b => b.SeriesId == seriesId && b.SeriesOrder == 1));
            var other = TestBooks.Book("Phv Other Home");
            other.AttachWork(work);
            db.Books.Add(other);
            await db.SaveChangesAsync();
        }

        Assert.Null(await FindAsync(seriesId, 1));
    }

    [Fact]
    public async Task Find_aDeletedPlaceholder_isNull()
    {
        var seriesId = await AddSetAsync("Phv Deleted Set");
        await new DeleteBookHandler(_factory).HandleAsync(new DeleteBook(await BookIdAsync(seriesId, 3)));

        Assert.Null(await FindAsync(seriesId, 3));
    }

    [Fact]
    public async Task Fill_putsTheFormOnTheBookAndKeepsItsCopyAndSeries()
    {
        var seriesId = await AddSetAsync("Phv Fill Set");
        var bookId = await BookIdAsync(seriesId, 2);

        await new FillPlaceholderVolumeHandler(_factory).HandleAsync(Fill(bookId));

        await using var db = _factory.CreateDbContext();
        var book = await db.Books
            .Include(b => b.Works).ThenInclude(w => w.Authors)
            .Include(b => b.Editions).ThenInclude(e => e.Copies)
            .Include(b => b.Editions).ThenInclude(e => e.Publisher)
            .SingleAsync(b => b.Id == bookId);
        Assert.Equal("Phv Real Title", book.Title);
        Assert.Equal("https://example.com/phv.jpg", book.DefaultCoverArtUrl);
        Assert.Equal(seriesId, book.SeriesId);
        Assert.Equal(2, book.SeriesOrder);
        var work = Assert.Single(book.Works);
        Assert.Equal("Phv Real Title", work.Title);
        Assert.Equal("A subtitle", work.Subtitle);
        Assert.Equal(["Phv Editor", "Phv Real Author"], work.Authors.Select(a => a.Name).Order().ToList());
        var edition = Assert.Single(book.Editions);
        Assert.Equal("9780000000011", edition.Isbn);
        Assert.Equal(BookFormat.TradePaperback, edition.Format);
        Assert.Equal(new DateOnly(1999, 5, 1), edition.DatePrinted);
        Assert.Equal("Phv Real Press", edition.Publisher?.Name);
        Assert.Equal("https://example.com/phv.jpg", edition.CoverUrl);
        Assert.Single(edition.Copies);
        Assert.Null(await FindAsync(seriesId, 2));
    }

    [Fact]
    public async Task Fill_aBookThatIsNotAPlaceholder_isRefused()
    {
        var seriesId = await AddSetAsync("Phv Refuse Set");
        var bookId = await BookIdAsync(seriesId, 1);
        await new FillPlaceholderVolumeHandler(_factory).HandleAsync(Fill(bookId));

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            new FillPlaceholderVolumeHandler(_factory).HandleAsync(Fill(bookId, "9780000000028")));

        Assert.Contains("no longer a placeholder", ex.Message);
    }

    [Fact]
    public async Task Fill_withAnIsbnAlreadyInTheLibrary_isRefusedAndChangesNothing()
    {
        var seriesId = await AddSetAsync("Phv Dup Set");
        await new FillPlaceholderVolumeHandler(_factory).HandleAsync(Fill(await BookIdAsync(seriesId, 1)));
        var second = await BookIdAsync(seriesId, 2);

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            new FillPlaceholderVolumeHandler(_factory).HandleAsync(Fill(second)));

        Assert.Contains("9780000000011", ex.Message);
        Assert.Contains("is already in the library", ex.Message);
        await using var db = _factory.CreateDbContext();
        Assert.Equal("Phv Dup Set, Volume 2", (await db.Books.SingleAsync(b => b.Id == second)).Title);
    }

    [Fact]
    public async Task Fill_aBlankIsbn_isRefused()
    {
        var seriesId = await AddSetAsync("Phv Blank Set");
        var bookId = await BookIdAsync(seriesId, 1);

        await Assert.ThrowsAsync<DomainRuleException>(() =>
            new FillPlaceholderVolumeHandler(_factory).HandleAsync(Fill(bookId, "  ")));
    }

    [Fact]
    public async Task Fill_aMissingBook_isNotFound() =>
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new FillPlaceholderVolumeHandler(_factory).HandleAsync(Fill(int.MaxValue)));
}
