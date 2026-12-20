using BookTracker.Application.Series;
using BookTracker.Data.Models;

namespace BookTracker.Tests;

// Integration tests for the series reading page: the header facts (counts,
// gaps, publisher, year span, top people) and the books with their covers,
// years and formats.
[Trait("Category", TestCategories.Integration)]
public class GetSeriesPageHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private Task<SeriesPage?> Load(int seriesId) =>
        new GetSeriesPageHandler(_factory).HandleAsync(new GetSeriesPage(seriesId));

    private async Task<int> SeedAsync(Series series, params Book[] books)
    {
        using var db = _factory.CreateDbContext();
        db.Series.Add(series);
        db.Books.AddRange(books);
        await db.SaveChangesAsync();
        return series.Id;
    }

    [Fact]
    public async Task MissingId_ReturnsNull()
    {
        Assert.Null(await Load(999999));
    }

    [Fact]
    public async Task Header_carriesTheSeriesFields_AndTheOwnedCount()
    {
        var series = TestSeries.Series(
            "Foundation", SeriesType.Series, author: "Isaac Asimov", expectedCount: 7, description: "Psychohistory");
        var seriesId = await SeedAsync(series,
            TestBooks.Book("Foundation", series: series, seriesOrder: 1),
            TestBooks.Book("Foundation and Empire", series: series, seriesOrder: 2),
            TestBooks.Book("Gone", series: series, seriesOrder: 3, deletedAt: DateTime.UtcNow),
            TestBooks.Book("Not in series"));

        var page = await Load(seriesId);

        Assert.NotNull(page);
        Assert.Equal(seriesId, page.Id);
        Assert.Equal("Foundation", page.Name);
        Assert.Equal("Isaac Asimov", page.Author);
        Assert.Equal(SeriesType.Series, page.Type);
        Assert.Equal(7, page.ExpectedCount);
        Assert.Equal("Psychohistory", page.Description);
        Assert.Equal(2, page.OwnedCount);
    }

    [Fact]
    public async Task MissingOrders_IgnoreAnInterquel_AndABookPastTheExpectedCount()
    {
        var series = TestSeries.Series("Witcher", SeriesType.Series, expectedCount: 5);
        var seriesId = await SeedAsync(series,
            TestBooks.Book("One", series: series, seriesOrder: 1),
            TestBooks.Book("Interquel", series: series, seriesOrder: 4, seriesOrderDisplay: "4.5"),
            TestBooks.Book("Three", series: series, seriesOrder: 3),
            TestBooks.Book("Seven", series: series, seriesOrder: 7),
            TestBooks.Book("Unnumbered", series: series));

        var page = await Load(seriesId);

        Assert.Equal([2, 4, 5], page!.MissingOrders);
        Assert.Equal(5, page.OwnedCount);
    }

    [Fact]
    public async Task MissingOrders_AreEmpty_WithoutAnExpectedCount()
    {
        var series = TestSeries.Series("Discworld", SeriesType.Collection);
        var seriesId = await SeedAsync(series, TestBooks.Book("Mort", series: series, seriesOrder: 4));

        var page = await Load(seriesId);

        Assert.Empty(page!.MissingOrders);
    }

    [Fact]
    public async Task Publisher_IsTheOneNamed_WhenEveryNamingEditionShares_It()
    {
        var gnome = new Publisher { Name = "Gnome Press" };
        var series = TestSeries.Series("Foundation");
        var seriesId = await SeedAsync(series,
            TestBooks.Book("One", series: series, seriesOrder: 1, editions:
                [TestEditions.Edition(publisher: gnome), TestEditions.Edition()]),
            TestBooks.Book("Two", series: series, seriesOrder: 2, editions:
                [TestEditions.Edition(publisher: gnome)]));

        var page = await Load(seriesId);

        Assert.Equal("Gnome Press", page!.Publisher);
    }

    [Fact]
    public async Task Publisher_IsNull_WhenTheNamesAreMixed()
    {
        var gnome = new Publisher { Name = "Gnome Press" };
        var bantam = new Publisher { Name = "Bantam" };
        var series = TestSeries.Series("Foundation");
        var seriesId = await SeedAsync(series,
            TestBooks.Book("One", series: series, seriesOrder: 1, editions: [TestEditions.Edition(publisher: gnome)]),
            TestBooks.Book("Two", series: series, seriesOrder: 2, editions: [TestEditions.Edition(publisher: bantam)]));

        var page = await Load(seriesId);

        Assert.Null(page!.Publisher);
    }

    [Fact]
    public async Task Publisher_IsNull_WhenNoneIsNamed()
    {
        var series = TestSeries.Series("Foundation");
        var seriesId = await SeedAsync(series,
            TestBooks.Book("One", series: series, seriesOrder: 1, editions: [TestEditions.Edition()]),
            TestBooks.Book("Two", series: series, seriesOrder: 2));

        var page = await Load(seriesId);

        Assert.Null(page!.Publisher);
    }

    [Fact]
    public async Task YearSpan_RunsFromTheEarliestToTheLatestBookYear()
    {
        var series = TestSeries.Series("Foundation");
        Book B(string title, int order, int? year) => TestBooks.Book(
            title, series: series, seriesOrder: order,
            works: [TestWorks.Work(title, firstPublishedDate: year is int y ? new DateOnly(y, 1, 1) : null)]);
        var seriesId = await SeedAsync(series,
            B("Second", 2, 1952), B("First", 1, 1951), B("Undated", 3, null), B("Late", 4, 1986));

        var page = await Load(seriesId);

        Assert.Equal(1951, page!.FirstYear);
        Assert.Equal(1986, page.LastYear);
        Assert.Equal([1951, 1952, null, 1986], page.Books.Select(b => b.Year));
    }

    [Fact]
    public async Task YearSpan_IsNull_WhenNoBookHasAYear()
    {
        var series = TestSeries.Series("Foundation");
        var seriesId = await SeedAsync(series, TestBooks.Book("One", series: series, works: [TestWorks.Work("One")]));

        var page = await Load(seriesId);

        Assert.Null(page!.FirstYear);
        Assert.Null(page.LastYear);
    }

    [Fact]
    public async Task TopPeople_CountAuthorCreditsOncePerBook_ByCountThenName_AtMostThree()
    {
        var preston = Author.Create("Douglas Preston");
        var child = Author.Create("Lincoln Child");
        var asimov = Author.Create("Isaac Asimov");
        var zelazny = Author.Create("Roger Zelazny");
        var editor = Author.Create("Ed Itor");
        var series = TestSeries.Series("Mixed");
        var seriesId = await SeedAsync(series,
            // Preston twice in one book still counts once for that book.
            TestBooks.Book("One", series: series, seriesOrder: 1, works:
                [TestWorks.Work("One a", preston), TestWorks.Work("One b", preston)]),
            TestBooks.Book("Two", series: series, seriesOrder: 2, works:
            [
                TestWorks.Work("Two", authorships:
                [
                    TestWorks.Authorship(child),
                    TestWorks.Authorship(preston, 1),
                    TestWorks.Authorship(editor, 0, AuthorRole.Editor),
                ]),
            ]),
            TestBooks.Book("Three", series: series, seriesOrder: 3, works: [TestWorks.Work("Three", child)]),
            TestBooks.Book("Four", series: series, seriesOrder: 4, works: [TestWorks.Work("Four", zelazny)]),
            TestBooks.Book("Five", series: series, seriesOrder: 5, works: [TestWorks.Work("Five", asimov)]),
            TestBooks.Book("Six", series: series, seriesOrder: 6, works:
            [
                TestWorks.Work("Six", authorships: [TestWorks.Authorship(editor, 0, AuthorRole.Editor)]),
            ]));

        var page = await Load(seriesId);

        // Preston and Child tie on two books, ordered by name; Asimov beats Zelazny
        // on the name tie for the third place; the editor is never counted.
        Assert.Equal(
            [new SeriesPagePerson("Douglas Preston", 2), new SeriesPagePerson("Lincoln Child", 2),
                new SeriesPagePerson("Isaac Asimov", 1)],
            page!.TopPeople);
    }

    [Fact]
    public async Task Books_AreInReadingOrder_WithCoversFormatsAndSubtitles()
    {
        var asimov = Author.Create("Isaac Asimov");
        var series = TestSeries.Series("Foundation");
        var seriesId = await SeedAsync(series,
            TestBooks.Book("Unnumbered", series: series, works: [TestWorks.Work("Unnumbered", asimov)]),
            TestBooks.Book("Second", series: series, seriesOrder: 2, coverUrl: "https://covers/2.jpg",
                works: [TestWorks.Work("Second", asimov, subtitle: "A subtitle")],
                editions:
                [
                    TestEditions.Edition(format: BookFormat.MassMarketPaperback),
                    TestEditions.Edition(format: BookFormat.Hardcover),
                    TestEditions.Edition(format: BookFormat.Hardcover),
                ]),
            TestBooks.Book("First", series: series, seriesOrder: 1, seriesOrderDisplay: "1",
                works: [TestWorks.Work("First a", asimov, subtitle: "Ignored"), TestWorks.Work("First b", asimov)]));

        var page = await Load(seriesId);

        Assert.Equal(["First", "Second", "Unnumbered"], page!.Books.Select(b => b.Title));
        var first = page.Books[0];
        Assert.Null(first.Subtitle); // two Works, so no single Work's subtitle
        Assert.Equal(1, first.SeriesOrder);
        Assert.Equal("1", first.SeriesOrderDisplay);
        Assert.Equal("Isaac Asimov", first.Author);
        Assert.Null(first.CoverUrl);
        Assert.Empty(first.Formats);
        var second = page.Books[1];
        Assert.Equal("A subtitle", second.Subtitle);
        Assert.Equal("https://covers/2.jpg", second.CoverUrl);
        Assert.Equal([BookFormat.Hardcover, BookFormat.MassMarketPaperback], second.Formats);
        Assert.Null(page.Books[2].SeriesOrder);
    }

    [Fact]
    public async Task Illustrators_AreTheIllustratorRoleNames_DistinctAcrossWorks_InCreditOrder()
    {
        var asimov = Author.Create("Isaac Asimov");
        var baynes = Author.Create("Pauline Baynes");
        var tenniel = Author.Create("John Tenniel");
        var series = TestSeries.Series("Foundation");
        var seriesId = await SeedAsync(series,
            TestBooks.Book("Illustrated", series: series, seriesOrder: 1, works:
            [
                TestWorks.Work("Part a", authorships:
                [
                    TestWorks.Authorship(asimov),
                    TestWorks.Authorship(tenniel, 2, AuthorRole.Illustrator),
                    TestWorks.Authorship(baynes, 1, AuthorRole.Illustrator),
                ]),
                // Baynes credited on a second Work of the same book still appears once.
                TestWorks.Work("Part b", authorships: [TestWorks.Authorship(baynes, 0, AuthorRole.Illustrator)]),
            ]),
            TestBooks.Book("Plain", series: series, seriesOrder: 2, works: [TestWorks.Work("Plain", asimov)]));

        var page = await Load(seriesId);

        Assert.Equal(["Pauline Baynes", "John Tenniel"], page!.Books[0].Illustrators);
        Assert.Equal("Isaac Asimov", page.Books[0].Author);
        Assert.Empty(page.Books[1].Illustrators);
    }
}
