using BookTracker.Application.Duplicates;
using BookTracker.Application.Series;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests;

// Integration tests for the numbered-set preview and add.
[Trait("Category", TestCategories.Integration)]
public class BookSetHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private static AddBookSet Add(string? name, string range, int? seriesId = null, params ContributorInput[] who) =>
        new(seriesId, name, SeriesType.Series, null,
            who.Length == 0 ? [new ContributorInput("Bsh Author", AuthorRole.Author)] : who,
            "Bsh Press", BookFormat.Hardcover, BookCondition.Good, null, BookCategory.NonFiction, range);

    [Fact]
    public async Task Add_aNewTwentyTwoVolumeSet_buildsEachBookWithItsParts()
    {
        var result = await new AddBookSetHandler(_factory).HandleAsync(Add("Bsh Man Myth", "1-22"));

        Assert.Equal(22, result.Added);
        await using var db = _factory.CreateDbContext();
        var series = await db.Series.SingleAsync(s => s.Id == result.SeriesId);
        Assert.Equal(22, series.ExpectedCount);
        var books = await db.Books
            .Include(b => b.Works).ThenInclude(w => w.Authors)
            .Include(b => b.Editions).ThenInclude(e => e.Copies)
            .Where(b => b.SeriesId == result.SeriesId).OrderBy(b => b.SeriesOrder).ToListAsync();
        Assert.Equal(Enumerable.Range(1, 22), books.Select(b => b.SeriesOrder!.Value));
        Assert.Equal("Bsh Man Myth, Volume 7", books[6].Title);
        Assert.All(books, b =>
        {
            Assert.Equal(BookStatus.Unread, b.Status);
            Assert.Equal(b.Title, Assert.Single(b.Works).Title);
            Assert.Equal("Bsh Author", Assert.Single(Assert.Single(b.Works).Authors).Name);
            var edition = Assert.Single(b.Editions);
            Assert.Null(edition.Isbn);
            Assert.Single(edition.Copies);
        });
        Assert.Equal(1, await db.Authors.CountAsync(a => a.Name == "Bsh Author"));
    }

    [Fact]
    public async Task AddAndPreview_onAnExistingSeries_skipThePresentVolumes()
    {
        int seriesId;
        await using (var db = _factory.CreateDbContext())
        {
            var series = TestSeries.Series("Bsh Existing");
            db.Books.Add(TestBooks.Book("Bsh Existing, Volume 3", series: series, seriesOrder: 3));
            db.Books.Add(TestBooks.Book("Bsh Existing, Volume 4", series: series, seriesOrder: 4));
            await db.SaveChangesAsync();
            seriesId = series.Id;
        }

        var preview = await new PreviewBookSetHandler(_factory).HandleAsync(new PreviewBookSet(seriesId, null, "1-5"));
        Assert.Equal(3, preview.Count);
        Assert.Equal([3, 4], preview.ExistingVolumes);
        Assert.Equal("Bsh Existing, Volume 1", preview.FirstTitle);
        Assert.Equal("Bsh Existing, Volume 5", preview.LastTitle);

        var result = await new AddBookSetHandler(_factory).HandleAsync(Add(null, "1-5", seriesId));
        Assert.Equal(3, result.Added);
        await using var check = _factory.CreateDbContext();
        Assert.Equal(5, await check.Books.CountAsync(b => b.SeriesId == seriesId));
    }

    [Fact]
    public async Task Add_theVolumesAreNotReportedAsDuplicatesOfEachOther()
    {
        await new AddBookSetHandler(_factory).HandleAsync(Add("Bsh Dup Set", "1-12"));

        var report = await new GetDuplicateReportHandler(_factory).HandleAsync(new GetDuplicateReport());

        Assert.DoesNotContain(report.Books, p => p.Lower.Title.StartsWith("Bsh Dup Set"));
    }

    [Fact]
    public async Task Add_withNoContributors_createsNothing()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() => new AddBookSetHandler(_factory).HandleAsync(
            Add("Bsh Nobody", "1-3") with { Contributors = [new ContributorInput("  ", AuthorRole.Author)] }));

        await using var db = _factory.CreateDbContext();
        Assert.False(await db.Series.AnyAsync(s => s.Name == "Bsh Nobody"));
        Assert.False(await db.Books.AnyAsync(b => b.Title.StartsWith("Bsh Nobody")));
    }

    [Fact]
    public async Task Add_aTranslatorRole_isRefused() =>
        await Assert.ThrowsAsync<DomainRuleException>(() => new AddBookSetHandler(_factory).HandleAsync(
            Add("Bsh Role", "1-2", null, new ContributorInput("Bsh T", AuthorRole.Translator))));

    [Fact]
    public async Task Add_aNewNameThatIsTaken_isRefused()
    {
        await using (var db = _factory.CreateDbContext())
        {
            db.Series.Add(TestSeries.Series("Bsh Taken"));
            await db.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<DomainRuleException>(() =>
            new AddBookSetHandler(_factory).HandleAsync(Add("bsh taken", "1-2")));
    }
}
