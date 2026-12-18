using BookTracker.Application.Series;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests;

// Integration tests for carrying out a set import against the database.
[Trait("Category", TestCategories.Integration)]
public class ApplySetImportHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private Task<SetImportResult> ApplyAsync(string name, int expected, params SetImportVolume[] volumes) =>
        new ApplySetImportHandler(_factory).HandleAsync(new ApplySetImport(
            new SetImportSeries(name, SeriesType.Series, expected, "Various", "Asi Press",
                BookFormat.Hardcover, BookCategory.Fiction),
            volumes));

    private static SetImportWork Work(string title, params ContributorInput[] people) => new(title, null, people, 1984);

    private static SetImportVolume Owned(int n, string? isbn = null, params SetImportWork[] works) => new(
        n, $"Asi Volume {n}", true, BookCondition.VeryGood, isbn, new DateOnly(2021, 3, 1), DatePrecision.Month,
        $"https://covers.example.org/asi/{n}.jpg", "Story one\nStory two",
        works.Length > 0 ? works : [Work($"Asi Volume {n}", new ContributorInput("Asi Writer", AuthorRole.Author),
            new ContributorInput("Asi Artist", AuthorRole.Illustrator))]);

    private static SetImportVolume Unowned(int n) => Owned(n) with { Owned = false };

    private async Task<List<Book>> BooksAsync(string seriesName)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Books
            .Include(b => b.Editions).ThenInclude(e => e.Copies)
            .Include(b => b.Editions).ThenInclude(e => e.Publisher)
            .Include(b => b.Works).ThenInclude(w => w.WorkAuthors).ThenInclude(wa => wa.Author)
            .Where(b => b.Series!.Name == seriesName)
            .OrderBy(b => b.SeriesOrder)
            .ToListAsync();
    }

    private async Task<int> AddSetAsync(string name) => (await new AddBookSetHandler(_factory).HandleAsync(new AddBookSet(
        null, name, SeriesType.Series, null, [new ContributorInput("Asi Placeholder Author", AuthorRole.Author)],
        "Asi Old Press", BookFormat.Hardcover, BookCondition.Good, null, BookCategory.Fiction, "1-3"))).SeriesId;

    [Fact]
    public async Task OwnedVolumes_areAdded_andGapsWriteNothing()
    {
        var result = await ApplyAsync("Asi New Set", 3,
            Owned(1, "9780306406157"),
            Owned(2, null, Work("Asi First", new ContributorInput("Asi Writer", AuthorRole.Author)),
                Work("Asi Second", new ContributorInput("Asi Other", AuthorRole.Author))),
            Unowned(3));

        Assert.True(result.SeriesCreated);
        Assert.Equal([1, 2], result.Added);
        var books = await BooksAsync("Asi New Set");
        Assert.Equal([1, 2], books.Select(b => b.SeriesOrder!.Value));
        var one = books[0];
        Assert.Equal("Story one\nStory two", one.Notes);
        var edition = Assert.Single(one.Editions);
        Assert.Equal(("9780306406157", "Asi Press", DatePrecision.Month), (edition.Isbn, edition.Publisher!.Name, edition.DatePrintedPrecision));
        Assert.Equal(BookCondition.VeryGood, Assert.Single(edition.Copies).Condition);
        Assert.Equal(["Asi Artist", "Asi Writer"], Assert.Single(one.Works).WorkAuthors.Select(wa => wa.Author.Name).Order());
        Assert.Equal(2, books[1].Works.Count);

        await using var db = _factory.CreateDbContext();
        Assert.Equal(3, (await db.Series.SingleAsync(s => s.Name == "Asi New Set")).ExpectedCount);
        Assert.Equal(1, await db.Authors.CountAsync(a => a.Name == "Asi Writer"));
    }

    [Fact]
    public async Task OwnedVolumeOverAPlaceholder_fillsIt_withoutAnIsbn()
    {
        var seriesId = await AddSetAsync("Asi Fill Set");

        var result = await ApplyAsync("Asi Fill Set", 3, Owned(2));

        Assert.Equal([2], result.Filled);
        Assert.Empty(result.Added);
        var books = await BooksAsync("Asi Fill Set");
        Assert.Equal(3, books.Count);
        var filled = books.Single(b => b.SeriesOrder == 2);
        Assert.Equal("Asi Volume 2", filled.Title);
        Assert.Equal("Story one\nStory two", filled.Notes);
        var work = Assert.Single(filled.Works);
        Assert.Equal("Asi Volume 2", work.Title);
        Assert.DoesNotContain(work.WorkAuthors, wa => wa.Author.Name == "Asi Placeholder Author");
        var edition = Assert.Single(filled.Editions);
        Assert.Equal(("Asi Press", "https://covers.example.org/asi/2.jpg"), (edition.Publisher!.Name, edition.CoverUrl));
        Assert.Null(edition.Isbn);
        Assert.Equal(seriesId, result.SeriesId);
    }

    [Fact]
    public async Task SecondRunOfTheSameFile_writesNothing()
    {
        await ApplyAsync("Asi Again Set", 3, Owned(1, "9780804429573"), Owned(2), Unowned(3));

        var second = await ApplyAsync("Asi Again Set", 3, Owned(1, "9780804429573"), Owned(2), Unowned(3));

        Assert.False(second.SeriesCreated);
        Assert.Null(second.ExpectedCountRaisedTo);
        Assert.Empty(second.Added);
        Assert.Empty(second.Filled);
        Assert.Equal(2, (await BooksAsync("Asi Again Set")).Count);
    }

    [Fact]
    public async Task VolumeWithNoIsbnRetitledInTheFile_isNotOverwrittenOnASecondRun()
    {
        await ApplyAsync("Asi Typo Set", 2, Owned(1));
        var before = Assert.Single(await BooksAsync("Asi Typo Set"));

        var second = await ApplyAsync("Asi Typo Set", 2, Owned(1) with { Title = "Asi Volume One Corrected", Notes = "Other" });

        Assert.Empty(second.Added);
        Assert.Empty(second.Filled);
        var after = Assert.Single(await BooksAsync("Asi Typo Set"));
        Assert.Equal((before.Title, before.Notes, before.UpdatedAt), (after.Title, after.Notes, after.UpdatedAt));
    }

    [Fact]
    public async Task VolumeWithNoIsbnRetitledInTheApp_isNotOverwrittenOnASecondRun()
    {
        await ApplyAsync("Asi Edit Set", 2, Owned(1));
        await using (var db = _factory.CreateDbContext())
        {
            var book = await db.Books.SingleAsync(b => b.Series!.Name == "Asi Edit Set");
            book.UpdateDetails("Asi Title From The App", book.Category, book.DefaultCoverArtUrl);
            await db.SaveChangesAsync();
        }
        var before = Assert.Single(await BooksAsync("Asi Edit Set"));

        var second = await ApplyAsync("Asi Edit Set", 2, Owned(1));

        Assert.Empty(second.Filled);
        var after = Assert.Single(await BooksAsync("Asi Edit Set"));
        Assert.Equal(("Asi Title From The App", before.UpdatedAt), (after.Title, after.UpdatedAt));
    }

    [Theory]
    [InlineData("9780000000033", "9780000000033")]
    [InlineData("0-306-40615-2", "9780306406157")]
    public async Task AConflict_writesNothingAtAll(string storedIsbn, string fileIsbn)
    {
        await using (var db = _factory.CreateDbContext())
        {
            db.Books.Add(TestBooks.Book("Asi Other Book", editions: [TestEditions.Edition(isbn: storedIsbn)]));
            await db.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("Asi Conflict Set", 3,
            Owned(1), Owned(2, fileIsbn)));

        await using var check = _factory.CreateDbContext();
        Assert.False(await check.Series.AnyAsync(s => s.Name == "Asi Conflict Set"));
        Assert.False(await check.Books.AnyAsync(b => b.Title.StartsWith("Asi Volume")));
    }

    [Fact]
    public async Task ExpectedCount_isRaisedButNeverLowered()
    {
        await AddSetAsync("Asi Count Set");

        var raised = await ApplyAsync("Asi Count Set", 5, Unowned(5));
        var lower = await ApplyAsync("Asi Count Set", 4, Unowned(4));

        Assert.Equal(5, raised.ExpectedCountRaisedTo);
        Assert.Null(lower.ExpectedCountRaisedTo);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(5, (await db.Series.SingleAsync(s => s.Name == "Asi Count Set")).ExpectedCount);
    }
}
