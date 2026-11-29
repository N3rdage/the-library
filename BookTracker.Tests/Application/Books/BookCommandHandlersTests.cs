using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BookTracker.Tests;

// Integration tests for the Books command handlers against the process-shared
// SQL Server container. Each `new TestDbContextFactory()` wipes + reseeds, so
// the factory instance is the clean-state harness AND the IDbContextFactory the
// handler runs against (no re-wipe between the seed and the act — the wipe only
// happens in the factory ctor).
[Trait("Category", TestCategories.Integration)]
public class BookCommandHandlersTests
{
    private readonly TestDbContextFactory _factory = new();

    private async Task<int> SeedBookAsync()
    {
        await using var db = _factory.CreateDbContext();
        var book = TestBooks.Book("Dune");
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return book.Id;
    }

    private async Task<int> SeedEditionAsync(int bookId, BookCondition firstCopy = BookCondition.Good) =>
        await new AddEditionToBookHandler(_factory).HandleAsync(
            new AddEditionToBook(bookId, null, BookFormat.Hardcover, null, DatePrecision.Day, null, null, firstCopy));

    [Fact]
    public async Task RateBook_persists()
    {
        var id = await SeedBookAsync();
        await new RateBookHandler(_factory).HandleAsync(new RateBook(id, 5));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(5, (await db.Books.FindAsync(id))!.Rating);
    }

    [Fact]
    public async Task RateBook_invalidRating_throwsDomainRule_andDoesNotPersist()
    {
        var id = await SeedBookAsync();
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            new RateBookHandler(_factory).HandleAsync(new RateBook(id, 9)));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(0, (await db.Books.FindAsync(id))!.Rating);
    }

    [Fact]
    public async Task RateBook_missingBook_throwsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new RateBookHandler(_factory).HandleAsync(new RateBook(424242, 3)));
    }

    [Fact]
    public async Task MarkBookRead_setsStatusRatingAndNotes_inOneSave()
    {
        var id = await SeedBookAsync();
        await new MarkBookReadHandler(_factory).HandleAsync(new MarkBookRead(id, 4, "great read"));

        await using var db = _factory.CreateDbContext();
        var book = await db.Books.FindAsync(id);
        Assert.Equal(BookStatus.Read, book!.Status);
        Assert.Equal(4, book.Rating);
        Assert.Equal("great read", book.Notes);
    }

    [Fact]
    public async Task MarkBookRead_nullNotes_leavesExistingNotesIntact()
    {
        int id;
        await using (var db = _factory.CreateDbContext())
        {
            var book = TestBooks.Book("Dune", notes: "keep me");
            db.Books.Add(book);
            await db.SaveChangesAsync();
            id = book.Id;
        }

        await new MarkBookReadHandler(_factory).HandleAsync(new MarkBookRead(id, 4, null));

        await using var verify = _factory.CreateDbContext();
        var saved = await verify.Books.FindAsync(id);
        Assert.Equal(BookStatus.Read, saved!.Status);
        Assert.Equal(4, saved.Rating);
        Assert.Equal("keep me", saved.Notes); // null notes preserved through the full handler path
    }

    [Fact]
    public async Task SetBookStatus_persists()
    {
        var id = await SeedBookAsync();
        await new SetBookStatusHandler(_factory).HandleAsync(new SetBookStatus(id, BookStatus.Reading));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(BookStatus.Reading, (await db.Books.FindAsync(id))!.Status);
    }

    [Fact]
    public async Task UpdateBookNotes_trimsAndPersists()
    {
        var id = await SeedBookAsync();
        await new UpdateBookNotesHandler(_factory).HandleAsync(new UpdateBookNotes(id, "  great  "));

        await using var db = _factory.CreateDbContext();
        Assert.Equal("great", (await db.Books.FindAsync(id))!.Notes);
    }

    [Fact]
    public async Task UpdateBookDetails_persists()
    {
        var id = await SeedBookAsync();
        await new UpdateBookDetailsHandler(_factory).HandleAsync(
            new UpdateBookDetails(id, "New Title", BookCategory.NonFiction, "http://c", null, null, null, null));

        await using var db = _factory.CreateDbContext();
        var book = await db.Books.FindAsync(id);
        Assert.Equal("New Title", book!.Title);
        Assert.Equal(BookCategory.NonFiction, book.Category);
    }

    [Fact]
    public async Task UpdateBookDetails_assignsThenClearsSeries()
    {
        int seriesId;
        await using (var db = _factory.CreateDbContext())
        {
            var series = TestSeries.Series("Discworld", SeriesType.Series);
            db.Series.Add(series);
            await db.SaveChangesAsync();
            seriesId = series.Id;
        }
        var bookId = await SeedBookAsync();

        // Assign via the Book-edit dialog path.
        await new UpdateBookDetailsHandler(_factory).HandleAsync(
            new UpdateBookDetails(bookId, "T", BookCategory.Fiction, null, seriesId, 3, null, null));
        await using (var db = _factory.CreateDbContext())
        {
            var book = await db.Books.FindAsync(bookId);
            Assert.Equal(seriesId, book!.SeriesId);
            Assert.Equal(3, book.SeriesOrder);
        }

        // A null SeriesId reconciles membership to "none" — clears the link + order.
        await new UpdateBookDetailsHandler(_factory).HandleAsync(
            new UpdateBookDetails(bookId, "T", BookCategory.Fiction, null, null, null, null, null));
        await using (var db = _factory.CreateDbContext())
        {
            var book = await db.Books.FindAsync(bookId);
            Assert.Null(book!.SeriesId);
            Assert.Null(book.SeriesOrder);
        }
    }

    [Fact]
    public async Task AddEditionToBook_createsEditionWithFirstCopy_andResolvesPublisher()
    {
        var id = await SeedBookAsync();
        var editionId = await new AddEditionToBookHandler(_factory).HandleAsync(
            new AddEditionToBook(id, "9781234567890", BookFormat.Hardcover, null, DatePrecision.Day, "Penguin", null, BookCondition.Fine));

        await using var db = _factory.CreateDbContext();
        var edition = await db.Editions.Include(e => e.Copies).Include(e => e.Publisher).FirstAsync(e => e.Id == editionId);
        Assert.Equal(id, edition.BookId);
        Assert.Equal(BookCondition.Fine, Assert.Single(edition.Copies).Condition);
        Assert.Equal("Penguin", edition.Publisher!.Name);
    }

    [Fact]
    public async Task AddEditionToBook_reusesExistingPublisher()
    {
        var id = await SeedBookAsync();
        var handler = new AddEditionToBookHandler(_factory);
        await handler.HandleAsync(new AddEditionToBook(id, null, BookFormat.Hardcover, null, DatePrecision.Day, "Tor", null, BookCondition.Good));
        await handler.HandleAsync(new AddEditionToBook(id, null, BookFormat.TradePaperback, null, DatePrecision.Day, "Tor", null, BookCondition.Good));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(1, await db.Publishers.CountAsync(p => p.Name == "Tor"));
    }

    [Fact]
    public async Task AddCopyToEdition_addsSecondCopy()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);

        var copyId = await new AddCopyToEditionHandler(_factory).HandleAsync(
            new AddCopyToEdition(editionId, BookCondition.Poor, null, "spare", null));

        await using var db = _factory.CreateDbContext();
        var copies = await db.Copies.Where(c => c.EditionId == editionId).ToListAsync();
        Assert.Equal(2, copies.Count);
        Assert.Contains(copies, c => c.Id == copyId && c.Condition == BookCondition.Poor);
    }

    [Fact]
    public async Task UpdateEdition_persistsFieldsAndPublisher()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);

        await new UpdateEditionHandler(_factory).HandleAsync(
            new UpdateEdition(editionId, "9780000000002", BookFormat.MassMarketPaperback, null, DatePrecision.Day, "Gollancz", "http://x"));

        await using var db = _factory.CreateDbContext();
        var edition = await db.Editions.Include(e => e.Publisher).FirstAsync(e => e.Id == editionId);
        Assert.Equal(BookFormat.MassMarketPaperback, edition.Format);
        Assert.Equal("9780000000002", edition.Isbn);
        Assert.Equal("Gollancz", edition.Publisher!.Name);
    }

    [Fact]
    public async Task UpdateCopy_persists()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);
        int copyId;
        await using (var seed = _factory.CreateDbContext())
            copyId = (await seed.Copies.FirstAsync(c => c.EditionId == editionId)).Id;

        await new UpdateCopyHandler(_factory).HandleAsync(new UpdateCopy(copyId, BookCondition.Fair, null, "worn", null));

        await using var db = _factory.CreateDbContext();
        var copy = await db.Copies.FindAsync(copyId);
        Assert.Equal(BookCondition.Fair, copy!.Condition);
        Assert.Equal("worn", copy.Notes);
    }

    [Fact]
    public async Task DeleteCopy_lastCopy_removesEdition()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);
        int copyId;
        await using (var seed = _factory.CreateDbContext())
            copyId = (await seed.Copies.FirstAsync(c => c.EditionId == editionId)).Id;

        await new DeleteCopyHandler(_factory).HandleAsync(new DeleteCopy(id, copyId));

        await using var db = _factory.CreateDbContext();
        Assert.Null(await db.Copies.FindAsync(copyId));
        Assert.Null(await db.Editions.FindAsync(editionId));
    }

    [Fact]
    public async Task DeleteCopy_nonLastCopy_keepsEdition()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);
        await new AddCopyToEditionHandler(_factory).HandleAsync(new AddCopyToEdition(editionId, BookCondition.Good, null, null, null));
        int firstCopyId;
        await using (var seed = _factory.CreateDbContext())
            firstCopyId = (await seed.Copies.Where(c => c.EditionId == editionId).OrderBy(c => c.Id).FirstAsync()).Id;

        await new DeleteCopyHandler(_factory).HandleAsync(new DeleteCopy(id, firstCopyId));

        await using var db = _factory.CreateDbContext();
        Assert.NotNull(await db.Editions.FindAsync(editionId));
        Assert.Equal(1, await db.Copies.CountAsync(c => c.EditionId == editionId));
    }

    [Fact]
    public async Task DeleteCopy_copyNotOnBook_throwsDomainRule()
    {
        var id = await SeedBookAsync();
        await SeedEditionAsync(id);

        await Assert.ThrowsAsync<DomainRuleException>(() =>
            new DeleteCopyHandler(_factory).HandleAsync(new DeleteCopy(id, 999999)));
    }

    [Fact]
    public async Task DeleteBook_softDeletes_andHardRemovesEditions()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);

        await new DeleteBookHandler(_factory).HandleAsync(new DeleteBook(id));

        await using var db = _factory.CreateDbContext();
        Assert.Null(await db.Books.FirstOrDefaultAsync(b => b.Id == id)); // hidden by the global query filter
        var tomb = await db.Books.IgnoreQueryFilters().FirstAsync(b => b.Id == id);
        Assert.NotNull(tomb.DeletedAt);
        Assert.Null(await db.Editions.FindAsync(editionId));
    }

    [Fact]
    public async Task DeleteBook_deletesExclusiveWorks_butKeepsSharedOnes()
    {
        int bookA, exclusiveId, sharedId;
        await using (var db = _factory.CreateDbContext())
        {
            var exclusive = TestWorks.Work("Exclusive", Author.Create("X"));
            var shared = TestWorks.Work("Shared", Author.Create("Y"));
            var a = TestBooks.Book("A", works: [exclusive, shared]);
            var b = TestBooks.Book("B", works: [shared]);
            db.Books.AddRange(a, b);
            await db.SaveChangesAsync();
            bookA = a.Id; exclusiveId = exclusive.Id; sharedId = shared.Id;
        }

        await new DeleteBookHandler(_factory).HandleAsync(new DeleteBook(bookA));

        await using var verify = _factory.CreateDbContext();
        Assert.Null(await verify.Works.FindAsync(exclusiveId)); // orphaned → deleted with the book
        var survivor = await verify.Works.Include(w => w.Books).FirstOrDefaultAsync(w => w.Id == sharedId);
        Assert.NotNull(survivor);          // still on book B → survives
        Assert.Single(survivor!.Books);
    }

    [Fact]
    public async Task SetEditionCover_persists()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);

        await new SetEditionCoverHandler(_factory).HandleAsync(new SetEditionCover(editionId, "http://cover", true));

        await using var db = _factory.CreateDbContext();
        var edition = await db.Editions.FindAsync(editionId);
        Assert.Equal("http://cover", edition!.CoverUrl);
        Assert.True(edition.IsUserSupplied);
    }

    [Fact]
    public async Task SetBookCover_persists()
    {
        var id = await SeedBookAsync();

        await new SetBookCoverHandler(_factory).HandleAsync(new SetBookCover(id, "http://cover"));

        await using var db = _factory.CreateDbContext();
        Assert.Equal("http://cover", (await db.Books.FindAsync(id))!.DefaultCoverArtUrl);
    }

    // The four below carry the persistence assertions the edit-dialog VM tests
    // made against SQL before they moved to a substituted dispatcher (#264).

    [Fact]
    public async Task UpdateBookDetails_trimsTitle()
    {
        var id = await SeedBookAsync();

        await new UpdateBookDetailsHandler(_factory).HandleAsync(
            new UpdateBookDetails(id, "  New title  ", BookCategory.Fiction, null, null, null, null, null));

        await using var db = _factory.CreateDbContext();
        Assert.Equal("New title", (await db.Books.FindAsync(id))!.Title);
    }

    private Task SaveSynopsisAsync(int bookId, string? synopsis) =>
        new UpdateBookDetailsHandler(_factory).HandleAsync(
            new UpdateBookDetails(bookId, "Dune", BookCategory.Fiction, null, null, null, null, synopsis));

    [Fact]
    public async Task UpdateBookDetails_writesSynopsisAsManual_thenClearsIt()
    {
        var id = await SeedBookAsync();

        await SaveSynopsisAsync(id, "  Spice.\n\nSand.  ");
        await using (var db = _factory.CreateDbContext())
        {
            var book = await db.Books.FindAsync(id);
            Assert.Equal("Spice.\n\nSand.", book!.Synopsis);
            Assert.Equal(SynopsisSource.Manual, book.SynopsisSource);
        }

        await SaveSynopsisAsync(id, "   ");
        await using (var db = _factory.CreateDbContext())
        {
            var book = await db.Books.FindAsync(id);
            Assert.Null(book!.Synopsis);
            Assert.Equal(SynopsisSource.None, book.SynopsisSource);
        }
    }

    [Fact]
    public async Task UpdateBookDetails_unchangedSynopsis_keepsItsSource_whileACaseChangeIsAnEdit()
    {
        var id = await SeedBookAsync();
        await using (var db = _factory.CreateDbContext())
        {
            (await db.Books.FindAsync(id))!.SetSynopsis("A desert planet.", SynopsisSource.OpenLibrary);
            await db.SaveChangesAsync();
        }

        await SaveSynopsisAsync(id, "A desert planet.");
        await using (var db = _factory.CreateDbContext())
            Assert.Equal(SynopsisSource.OpenLibrary, (await db.Books.FindAsync(id))!.SynopsisSource);

        // The column's collation ignores case; the comparison must not.
        await SaveSynopsisAsync(id, "A Desert Planet.");
        await using (var db = _factory.CreateDbContext())
        {
            var book = await db.Books.FindAsync(id);
            Assert.Equal("A Desert Planet.", book!.Synopsis);
            Assert.Equal(SynopsisSource.Manual, book.SynopsisSource);
        }
    }

    [Fact]
    public async Task UpdateBookDetails_overlongSynopsis_isRefused()
    {
        var id = await SeedBookAsync();

        await Assert.ThrowsAsync<DomainRuleException>(() =>
            SaveSynopsisAsync(id, new string('x', SynopsisRules.MaxLength + 1)));
    }

    [Fact]
    public async Task AddEditionToBook_blankIsbn_persistsNull()
    {
        var id = await SeedBookAsync();

        var editionId = await new AddEditionToBookHandler(_factory).HandleAsync(
            new AddEditionToBook(id, "   ", BookFormat.Hardcover, null, DatePrecision.Day, null, null, BookCondition.Good));

        await using var db = _factory.CreateDbContext();
        Assert.Null((await db.Editions.FindAsync(editionId))!.Isbn);
    }

    [Fact]
    public async Task AddCopyToEdition_trimsNotes()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);

        var copyId = await new AddCopyToEditionHandler(_factory).HandleAsync(
            new AddCopyToEdition(editionId, BookCondition.Fine, null, "  signed  ", null));

        await using var db = _factory.CreateDbContext();
        Assert.Equal("signed", (await db.Copies.FindAsync(copyId))!.Notes);
    }

    [Fact]
    public async Task UpdateCopy_blankNotes_persistsNull()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);
        int copyId;
        await using (var seed = _factory.CreateDbContext())
            copyId = (await seed.Copies.FirstAsync(c => c.EditionId == editionId)).Id;
        await new UpdateCopyHandler(_factory).HandleAsync(new UpdateCopy(copyId, BookCondition.Good, null, "old", null));

        await new UpdateCopyHandler(_factory).HandleAsync(new UpdateCopy(copyId, BookCondition.Fair, null, "", null));

        await using var db = _factory.CreateDbContext();
        var copy = await db.Copies.FindAsync(copyId);
        Assert.Equal(BookCondition.Fair, copy!.Condition);
        Assert.Null(copy.Notes);
    }

    [Fact]
    public async Task AddCopyToEdition_savesTrimmedLabel()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);

        var copyId = await new AddCopyToEditionHandler(_factory).HandleAsync(
            new AddCopyToEdition(editionId, BookCondition.Fine, null, null, "  signed  "));

        await using var db = _factory.CreateDbContext();
        Assert.Equal("signed", (await db.Copies.FindAsync(copyId))!.Label);
    }

    [Fact]
    public async Task UpdateCopy_savesLabel_andBlankClearsIt()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);
        int copyId;
        await using (var seed = _factory.CreateDbContext())
            copyId = (await seed.Copies.FirstAsync(c => c.EditionId == editionId)).Id;

        await new UpdateCopyHandler(_factory).HandleAsync(new UpdateCopy(copyId, BookCondition.Good, null, null, "Dad's"));
        await using (var afterSave = _factory.CreateDbContext())
            Assert.Equal("Dad's", (await afterSave.Copies.FindAsync(copyId))!.Label);

        await new UpdateCopyHandler(_factory).HandleAsync(new UpdateCopy(copyId, BookCondition.Good, null, null, "  "));

        await using var db = _factory.CreateDbContext();
        Assert.Null((await db.Copies.FindAsync(copyId))!.Label);
    }

    [Fact]
    public async Task UpdateCopy_labelTooLong_isRefused_andNothingChanges()
    {
        var id = await SeedBookAsync();
        var editionId = await SeedEditionAsync(id);
        int copyId;
        await using (var seed = _factory.CreateDbContext())
            copyId = (await seed.Copies.FirstAsync(c => c.EditionId == editionId)).Id;

        await Assert.ThrowsAsync<DomainRuleException>(() => new UpdateCopyHandler(_factory).HandleAsync(
            new UpdateCopy(copyId, BookCondition.Poor, null, null, new string('x', Copy.LabelMaxLength + 1))));

        await using var db = _factory.CreateDbContext();
        var copy = await db.Copies.FindAsync(copyId);
        Assert.Null(copy!.Label);
        Assert.NotEqual(BookCondition.Poor, copy.Condition);
    }
}
