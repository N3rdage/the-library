using BookTracker.Application.Books;
using BookTracker.Application.Series;
using BookTracker.Application.Works;
using BookTracker.Data.Models;
using BookTracker.Tools.SetImport;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests;

// Integration tests for planning a set import against the database.
[Trait("Category", TestCategories.Integration)]
public class PlanSetImportHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private Task<SetImportPlan> PlanAsync(string seriesName, params PlanSetImportVolume[] volumes) =>
        new PlanSetImportHandler(_factory).HandleAsync(new PlanSetImport(seriesName, volumes));

    // A set made like Add a set: volumes 1-3 of placeholders, no ISBN.
    private async Task<int> AddSetAsync(string name)
    {
        var result = await new AddBookSetHandler(_factory).HandleAsync(new AddBookSet(
            null, name, SeriesType.Series, null, [new ContributorInput("Psi Author", AuthorRole.Author)],
            "Psi Press", BookFormat.Hardcover, BookCondition.Good, null, BookCategory.Fiction, "1-3"));
        return result.SeriesId;
    }

    private async Task<int> BookIdAsync(int seriesId, int order)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Books.Where(b => b.SeriesId == seriesId && b.SeriesOrder == order).Select(b => b.Id).SingleAsync();
    }

    private async Task GiveIsbnAsync(int seriesId, int order, string isbn)
    {
        await using var db = _factory.CreateDbContext();
        var edition = await db.Editions.SingleAsync(e => e.Book.SeriesId == seriesId && e.Book.SeriesOrder == order);
        edition.UpdateDetails(isbn, BookFormat.Hardcover, null, DatePrecision.Day, null, null);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task NewSeries_plansOwnedAsAddAndUnownedAsGap()
    {
        var plan = await PlanAsync("Psi New Set",
            new PlanSetImportVolume(1, true, null), new PlanSetImportVolume(2, false, null));

        Assert.Null(plan.Series);
        Assert.Equal(SetImportVolumeStatus.Add, plan.Volumes[0].Status);
        Assert.Equal(SetImportVolumeStatus.Gap, plan.Volumes[1].Status);
    }

    [Fact]
    public async Task PlaceholderMadeLikeAddASet_plansFillWhenOwned()
    {
        var seriesId = await AddSetAsync("Psi Fill Set");
        var bookId = await BookIdAsync(seriesId, 2);

        var plan = await PlanAsync("Psi Fill Set",
            new PlanSetImportVolume(2, true, "9780000000019"), new PlanSetImportVolume(3, false, null));

        Assert.Equal(seriesId, plan.Series!.Id);
        Assert.Equal(new SetImportVolumePlan(2, SetImportVolumeStatus.Fill, bookId, null), plan.Volumes[0]);
        Assert.Equal(SetImportVolumeStatus.AlreadyThere, plan.Volumes[1].Status);
    }

    // A placeholder-shaped book that no longer has Add a set's title (retitled in the app,
    // or an imported volume with no ISBN) is a real book: it is not filled.
    [Fact]
    public async Task PlaceholderShapedBookWithAnotherTitle_plansAlreadyThere()
    {
        var seriesId = await AddSetAsync("Psi Echo Set");
        var bookId = await BookIdAsync(seriesId, 2);
        await using (var db = _factory.CreateDbContext())
        {
            var book = await db.Books.SingleAsync(b => b.Id == bookId);
            book.UpdateDetails("Psi Echo Proper Title", book.Category, book.DefaultCoverArtUrl);
            await db.SaveChangesAsync();
        }

        var plan = await PlanAsync("Psi Echo Set", new PlanSetImportVolume(2, true, null));

        Assert.Equal(new SetImportVolumePlan(2, SetImportVolumeStatus.AlreadyThere, bookId, null), plan.Volumes[0]);
    }

    [Fact]
    public async Task BookWithAnIsbnAtTheOrder_plansAlreadyThere()
    {
        var seriesId = await AddSetAsync("Psi There Set");
        await GiveIsbnAsync(seriesId, 1, "9780000000026");

        var plan = await PlanAsync("Psi There Set", new PlanSetImportVolume(1, true, null));

        Assert.Equal(SetImportVolumeStatus.AlreadyThere, plan.Volumes[0].Status);
    }

    [Fact]
    public async Task TwoBooksAtTheOrder_planAConflict()
    {
        var seriesId = await AddSetAsync("Psi Twin Set");
        await using (var db = _factory.CreateDbContext())
        {
            db.Books.Add(TestBooks.Book("Psi Second Copy Of One", seriesId: seriesId, seriesOrder: 1));
            await db.SaveChangesAsync();
        }

        var plan = await PlanAsync("Psi Twin Set", new PlanSetImportVolume(1, true, null));

        Assert.Equal(SetImportVolumeStatus.Conflict, plan.Volumes[0].Status);
        Assert.NotNull(plan.Volumes[0].Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IsbnOwnedByAnotherBook_plansAConflict(bool ownerIsDeleted)
    {
        var seriesId = await AddSetAsync("Psi Isbn Set");
        await using (var db = _factory.CreateDbContext())
        {
            db.Books.Add(TestBooks.Book(
                "Psi Other Book",
                editions: [TestEditions.Edition(isbn: "9780000000033")],
                deletedAt: ownerIsDeleted ? DateTime.UtcNow : null));
            await db.SaveChangesAsync();
        }

        var plan = await PlanAsync("Psi Isbn Set",
            new PlanSetImportVolume(1, true, "9780000000033"), new PlanSetImportVolume(4, true, "9780000000033"));

        Assert.Equal(SetImportVolumeStatus.Conflict, plan.Volumes[0].Status);
        Assert.Equal(SetImportVolumeStatus.Conflict, plan.Volumes[1].Status);
    }

    [Theory]
    [InlineData("978-0-306-40615-7", "9780306406157")]
    [InlineData("0306406152", "9780306406157")]
    [InlineData("9780306406157", "0-306-40615-2")]
    public async Task IsbnStoredInAnotherForm_isStillMatched(string stored, string inFile)
    {
        await AddSetAsync("Psi Forms Set");
        await using (var db = _factory.CreateDbContext())
        {
            db.Books.Add(TestBooks.Book("Psi Forms Owner", editions: [TestEditions.Edition(isbn: stored)]));
            await db.SaveChangesAsync();
        }

        var plan = await PlanAsync("Psi Forms Set", new PlanSetImportVolume(1, true, IsbnForms.Normalise(inFile)));

        Assert.Equal(SetImportVolumeStatus.Conflict, plan.Volumes[0].Status);
    }

    [Fact]
    public async Task IsbnOwnedByTheSlotsOwnBook_plansAlreadyThere()
    {
        var seriesId = await AddSetAsync("Psi Same Set");
        var bookId = await BookIdAsync(seriesId, 2);
        await GiveIsbnAsync(seriesId, 2, "9780000000040");

        var plan = await PlanAsync("Psi Same Set", new PlanSetImportVolume(2, true, "9780000000040"));

        Assert.Equal(new SetImportVolumePlan(2, SetImportVolumeStatus.AlreadyThere, bookId, null), plan.Volumes[0]);
    }

    [Fact]
    public async Task SeriesName_isMatchedIgnoringCaseAndSpaces()
    {
        var seriesId = await AddSetAsync("Psi Case Set");

        var plan = await PlanAsync("  PSI case SET ", new PlanSetImportVolume(1, true, null));

        Assert.Equal(seriesId, plan.Series!.Id);
        Assert.Equal(SetImportVolumeStatus.Fill, plan.Volumes[0].Status);
    }

    [Fact]
    public async Task PlanAndPrinter_agreeOnTheExistingSeriesLine()
    {
        await AddSetAsync("Psi Line Set");

        var plan = await PlanAsync("Psi Line Set", new PlanSetImportVolume(1, true, null));

        Assert.Equal(
            "Uses existing series \"Psi Line Set\" (Series, expected count 3), raising expected count from 3 to 5.",
            PlanPrinter.SeriesLine(
                new SeriesSpec("Psi Line Set", SeriesType.Series, 5, null, null,
                    BookFormat.Hardcover, BookCategory.Fiction, BookCondition.Good),
                plan.Series));
    }
}
