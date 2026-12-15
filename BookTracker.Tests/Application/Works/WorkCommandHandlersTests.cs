using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BookTracker.Tests;

// Integration tests for the Works command handlers against the SQL container.
[Trait("Category", TestCategories.Integration)]
public class WorkCommandHandlersTests
{
    private readonly TestDbContextFactory _factory = new();

    private async Task<(int bookId, int workId)> SeedBookWithWorkAsync(string title = "Mort")
    {
        await using var db = _factory.CreateDbContext();
        var work = TestWorks.Work(title, Author.Create("Pratchett"));
        var book = TestBooks.Book("Book", works: [work]);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return (book.Id, work.Id);
    }

    private async Task<int> SeedBareBookAsync(string title = "Bare")
    {
        await using var db = _factory.CreateDbContext();
        var book = TestBooks.Book(title);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return book.Id;
    }

    [Fact]
    public async Task RenameWork_changesTheTitle()
    {
        var (_, workId) = await SeedBookWithWorkAsync("Teh Mort");

        await new RenameWorkHandler(_factory).HandleAsync(new RenameWork(workId, "Teh Mort", "The Mort"));

        await using var db = _factory.CreateDbContext();
        Assert.Equal("The Mort", (await db.Works.SingleAsync(w => w.Id == workId)).Title);
    }

    [Fact]
    public async Task RenameWork_whenTheTitleHasChanged_isRefused()
    {
        var (_, workId) = await SeedBookWithWorkAsync("Mort");

        await Assert.ThrowsAsync<DomainRuleException>(() =>
            new RenameWorkHandler(_factory).HandleAsync(new RenameWork(workId, "Teh Mort", "The Mort")));

        await using var db = _factory.CreateDbContext();
        Assert.Equal("Mort", (await db.Works.SingleAsync(w => w.Id == workId)).Title);
    }

    [Fact]
    public async Task RenameWork_whenTheWorkIsGone_isNotFound() =>
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new RenameWorkHandler(_factory).HandleAsync(new RenameWork(999999, "A", "B")));

    [Fact]
    public async Task AttachWorkToBook_attachesExistingWork_toASecondBook()
    {
        var (_, workId) = await SeedBookWithWorkAsync("Shared Story");
        var targetBook = await SeedBareBookAsync("Compendium");

        var title = await new AttachWorkToBookHandler(_factory).HandleAsync(new AttachWorkToBook(targetBook, workId));

        Assert.Equal("Shared Story", title);
        await using var db = _factory.CreateDbContext();
        var work = await db.Works.Include(w => w.Books).FirstAsync(w => w.Id == workId);
        Assert.Equal(2, work.Books.Count); // now on both books
    }

    [Fact]
    public async Task AttachWorkToBook_alreadyOnBook_returnsNull()
    {
        var (bookId, workId) = await SeedBookWithWorkAsync();
        var result = await new AttachWorkToBookHandler(_factory).HandleAsync(new AttachWorkToBook(bookId, workId));
        Assert.Null(result);
    }

    [Fact]
    public async Task RemoveWorkFromBook_exclusiveWork_deletesIt()
    {
        var (bookId, workId) = await SeedBookWithWorkAsync();

        var title = await new RemoveWorkFromBookHandler(_factory).HandleAsync(new RemoveWorkFromBook(bookId, workId));

        Assert.Equal("Mort", title);
        await using var db = _factory.CreateDbContext();
        Assert.Null(await db.Works.FindAsync(workId)); // orphaned → deleted
    }

    [Fact]
    public async Task RemoveWorkFromBook_sharedWork_keepsItOnTheOtherBook()
    {
        int bookA, workId;
        await using (var db = _factory.CreateDbContext())
        {
            var work = TestWorks.Work("Shared", Author.Create("A"));
            var a = TestBooks.Book("A", works: [work]);
            var b = TestBooks.Book("B", works: [work]);
            db.Books.AddRange(a, b);
            await db.SaveChangesAsync();
            bookA = a.Id; workId = work.Id;
        }

        await new RemoveWorkFromBookHandler(_factory).HandleAsync(new RemoveWorkFromBook(bookA, workId));

        await using var verify = _factory.CreateDbContext();
        var survivor = await verify.Works.Include(w => w.Books).FirstOrDefaultAsync(w => w.Id == workId);
        Assert.NotNull(survivor);              // not orphaned — survives
        Assert.Single(survivor!.Books);
    }

    [Fact]
    public async Task CreateWorkOnBook_createsWorkAttachedWithAuthorAndGenre()
    {
        var bookId = await SeedBareBookAsync();
        int genreId;
        await using (var db = _factory.CreateDbContext())
        {
            var g = Genre.Create("Fantasy");
            db.Genres.Add(g);
            await db.SaveChangesAsync();
            genreId = g.Id;
        }

        var workId = await new CreateWorkOnBookHandler(_factory).HandleAsync(new CreateWorkOnBook(
            bookId, "New Story", "A Subtitle", ["Brand New Author"], [],
            new DateOnly(2001, 1, 1), DatePrecision.Year, [genreId]));

        Assert.NotNull(workId);
        await using var verify = _factory.CreateDbContext();
        var work = await verify.Works
            .Include(w => w.Books)
            .Include(w => w.WorkAuthors).ThenInclude(wa => wa.Author)
            .Include(w => w.Genres)
            .FirstAsync(w => w.Id == workId);
        Assert.Equal("New Story", work.Title);
        Assert.Contains(work.Books, b => b.Id == bookId);          // born attached
        Assert.Equal("Brand New Author", work.WorkAuthors.Single().Author.Name);
        Assert.Contains(work.Genres, g => g.Id == genreId);
    }

    [Fact]
    public async Task CreateWorkOnBook_noContributors_returnsNull_andCreatesNothing()
    {
        var bookId = await SeedBareBookAsync();

        var workId = await new CreateWorkOnBookHandler(_factory).HandleAsync(new CreateWorkOnBook(
            bookId, "Orphan", null, [], [], null, DatePrecision.Day, []));

        Assert.Null(workId);
        await using var db = _factory.CreateDbContext();
        Assert.Empty(db.Works);
    }

    [Fact]
    public async Task UpdateWork_persistsTitleAndAuthor()
    {
        var (_, workId) = await SeedBookWithWorkAsync();

        await new UpdateWorkHandler(_factory).HandleAsync(new UpdateWork(
            workId, "Mort (revised)", null, ["Terry Pratchett"], [],
            null, DatePrecision.Day, [], null));

        await using var verify = _factory.CreateDbContext();
        var work = await verify.Works.Include(w => w.WorkAuthors).ThenInclude(wa => wa.Author).FirstAsync(w => w.Id == workId);
        Assert.Equal("Mort (revised)", work.Title);
        Assert.Equal("Terry Pratchett", work.WorkAuthors.Single().Author.Name);
    }

    [Fact]
    public async Task UpdateWork_missing_throwsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new UpdateWorkHandler(_factory).HandleAsync(new UpdateWork(
                424242, "x", null, ["A"], [], null, DatePrecision.Day, [], null)));
    }

    [Fact]
    public async Task AttachWorksToBook_mixOfNewAndExisting_attachesAll()
    {
        var (_, existingWorkId) = await SeedBookWithWorkAsync("Apt Pupil");
        var targetBook = await SeedBareBookAsync("Four Past Midnight");

        var rows = new List<WorkRow>
        {
            new(null, "The Library Policeman", null, null, DatePrecision.Day, ["Stephen King"], [], []),
            new(existingWorkId, "Apt Pupil", null, null, DatePrecision.Day, [], [], []),
        };

        var count = await new AttachWorksToBookHandler(_factory).HandleAsync(
            new AttachWorksToBook(targetBook, rows, SingleAuthor: false, SingleGenre: false, SharedAuthors: [], SharedGenreIds: []));

        Assert.Equal(2, count);
        await using var db = _factory.CreateDbContext();
        var book = await db.Books.Include(b => b.Works).FirstAsync(b => b.Id == targetBook);
        Assert.Equal(2, book.Works.Count);
        Assert.Contains(book.Works, w => w.Id == existingWorkId);
        Assert.Contains(book.Works, w => w.Title == "The Library Policeman");
    }

    [Fact]
    public async Task CreateWorkOnBook_appendsAfterExistingWorks_inCaptureOrderNotAlphabetical()
    {
        // Seed a work whose title sorts LAST alphabetically, so "capture order"
        // and "alphabetical" disagree — the read must honour capture order.
        var (bookId, _) = await SeedBookWithWorkAsync("Zebra");

        await new CreateWorkOnBookHandler(_factory).HandleAsync(new CreateWorkOnBook(
            bookId, "Apple", null, ["Some Author"], [], null, DatePrecision.Day, []));

        var detail = await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(bookId));
        // Zebra was captured first → stays first, even though "Apple" < "Zebra".
        Assert.Equal(["Zebra", "Apple"], detail!.Works.Select(w => w.Title).ToArray());

        // And the join carries an explicit 0,1 sequence (the reorder key).
        await using var db = _factory.CreateDbContext();
        var orders = await db.Set<BookWork>()
            .Where(bw => bw.BookId == bookId)
            .OrderBy(bw => bw.Order)
            .Select(bw => new { bw.Work.Title, bw.Order })
            .ToListAsync();
        Assert.Equal(0, orders.Single(o => o.Title == "Zebra").Order);
        Assert.Equal(1, orders.Single(o => o.Title == "Apple").Order);
    }

    [Fact]
    public async Task AttachWorksToBook_preservesDialogRowOrder()
    {
        var bookId = await SeedBareBookAsync("Anthology");

        // Rows given in a deliberately non-alphabetical order.
        var rows = new List<WorkRow>
        {
            new(null, "Charlie", null, null, DatePrecision.Day, ["A"], [], []),
            new(null, "Alpha", null, null, DatePrecision.Day, ["A"], [], []),
            new(null, "Bravo", null, null, DatePrecision.Day, ["A"], [], []),
        };

        await new AttachWorksToBookHandler(_factory).HandleAsync(
            new AttachWorksToBook(bookId, rows, SingleAuthor: false, SingleGenre: false, SharedAuthors: [], SharedGenreIds: []));

        var detail = await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(bookId));
        Assert.Equal(["Charlie", "Alpha", "Bravo"], detail!.Works.Select(w => w.Title).ToArray());
    }

    private async Task<(int bookId, List<int> workIds)> SeedMultiWorkBookAsync(params string[] titles)
    {
        await using var db = _factory.CreateDbContext();
        var author = Author.Create("Seed Author");
        var book = TestBooks.Book("Anthology");
        foreach (var t in titles)
        {
            var w = TestWorks.Work(t, author);
            book.AttachWork(w);   // appends 0,1,2… in title order
        }
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return (book.Id, book.BookWorks.OrderBy(bw => bw.Order).Select(bw => bw.Work.Id).ToList());
    }

    [Fact]
    public async Task ReorderWorks_persistsNewOrder()
    {
        var (bookId, ids) = await SeedMultiWorkBookAsync("A", "B", "C");

        var ok = await new ReorderWorksHandler(_factory).HandleAsync(
            new ReorderWorks(bookId, [ids[2], ids[0], ids[1]]));   // C, A, B

        Assert.True(ok);
        var detail = await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(bookId));
        Assert.Equal(["C", "A", "B"], detail!.Works.Select(w => w.Title).ToArray());
    }

    [Fact]
    public async Task ReorderWorks_staleListMissingAWork_appendsItPreservingOrder()
    {
        var (bookId, ids) = await SeedMultiWorkBookAsync("A", "B", "C");

        // The client raced a concurrent add/remove and only sends C, A (B missing).
        // B must survive — appended after the listed works, keeping its old spot.
        var ok = await new ReorderWorksHandler(_factory).HandleAsync(
            new ReorderWorks(bookId, [ids[2], ids[0]]));

        Assert.True(ok);
        var detail = await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(bookId));
        Assert.Equal(["C", "A", "B"], detail!.Works.Select(w => w.Title).ToArray());
    }

    [Fact]
    public async Task ReorderWorks_bookMissing_returnsFalse()
    {
        var ok = await new ReorderWorksHandler(_factory).HandleAsync(new ReorderWorks(424242, [1, 2]));
        Assert.False(ok);
    }

    [Fact]
    public async Task AttachWorksToBook_allBlankRows_throwsUserFacing()
    {
        var bookId = await SeedBareBookAsync();
        var rows = new List<WorkRow> { new(null, "   ", null, null, DatePrecision.Day, [], [], []) };

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            new AttachWorksToBookHandler(_factory).HandleAsync(
                new AttachWorksToBook(bookId, rows, false, false, [], [])));
        Assert.Contains("at least one work", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // The three below carry the persistence assertions WorkEditDialogViewModelTests
    // made against SQL before it moved to a substituted dispatcher (#264).

    [Fact]
    public async Task UpdateWork_trimsTitle_andPersistsSubtitleAndDate()
    {
        var (_, workId) = await SeedBookWithWorkAsync("Old");

        await new UpdateWorkHandler(_factory).HandleAsync(new UpdateWork(
            workId, "  Mort  ", "A Discworld Novel", ["Pratchett"], [],
            new DateOnly(1987, 1, 1), DatePrecision.Year, [], null));

        await using var verify = _factory.CreateDbContext();
        var work = await verify.Works.FirstAsync(w => w.Id == workId);
        Assert.Equal("Mort", work.Title);
        Assert.Equal("A Discworld Novel", work.Subtitle);
        Assert.Equal(new DateOnly(1987, 1, 1), work.FirstPublishedDate);
        Assert.Equal(DatePrecision.Year, work.FirstPublishedDatePrecision);
    }

    [Fact]
    public async Task UpdateWork_reusesExistingAuthorByName()
    {
        var (_, workId) = await SeedBookWithWorkAsync();
        int existingAuthorId;
        await using (var db = _factory.CreateDbContext())
        {
            var existing = Author.Create("Terry Pratchett");
            db.Authors.Add(existing);
            await db.SaveChangesAsync();
            existingAuthorId = existing.Id;
        }

        await new UpdateWorkHandler(_factory).HandleAsync(new UpdateWork(
            workId, "Mort", null, ["Terry Pratchett"], [], null, DatePrecision.Day, [], null));

        await using var verify = _factory.CreateDbContext();
        var work = await verify.Works.Include(w => w.WorkAuthors).FirstAsync(w => w.Id == workId);
        Assert.Equal(existingAuthorId, work.WorkAuthors.Single().AuthorId);
        Assert.Equal(2, await verify.Authors.CountAsync()); // seed author + the reused one, no new row
    }

    [Fact]
    public async Task UpdateWork_reconcilesGenreSelection()
    {
        var (_, workId) = await SeedBookWithWorkAsync();
        int horrorId;
        await using (var db = _factory.CreateDbContext())
        {
            var fantasy = Genre.Create("Fantasy");
            var horror = Genre.Create("Horror");
            db.Genres.AddRange(fantasy, horror);
            var work = await db.Works.Include(w => w.Genres).FirstAsync(w => w.Id == workId);
            work.SetGenres([fantasy]); // starts with Fantasy
            await db.SaveChangesAsync();
            horrorId = horror.Id;
        }

        // Swap selection: drop Fantasy, add Horror.
        await new UpdateWorkHandler(_factory).HandleAsync(new UpdateWork(
            workId, "Mort", null, ["Pratchett"], [], null, DatePrecision.Day, [horrorId], null));

        await using var verify = _factory.CreateDbContext();
        var saved = await verify.Works.Include(w => w.Genres).FirstAsync(w => w.Id == workId);
        Assert.Equal(horrorId, Assert.Single(saved.Genres).Id);
    }

    private Task SaveSynopsisAsync(int workId, string? synopsis) =>
        new UpdateWorkHandler(_factory).HandleAsync(new UpdateWork(
            workId, "Mort", null, ["Pratchett"], [], null, DatePrecision.Day, [], synopsis));

    [Fact]
    public async Task UpdateWork_writesSynopsisAsManual_thenClearsIt()
    {
        var (_, workId) = await SeedBookWithWorkAsync();

        await SaveSynopsisAsync(workId, "  Death takes an apprentice.  ");
        await using (var db = _factory.CreateDbContext())
        {
            var work = await db.Works.FirstAsync(w => w.Id == workId);
            Assert.Equal("Death takes an apprentice.", work.Synopsis);
            Assert.Equal(SynopsisSource.Manual, work.SynopsisSource);
        }

        await SaveSynopsisAsync(workId, null);
        await using (var db = _factory.CreateDbContext())
        {
            var work = await db.Works.FirstAsync(w => w.Id == workId);
            Assert.Null(work.Synopsis);
            Assert.Equal(SynopsisSource.None, work.SynopsisSource);
        }
    }

    [Fact]
    public async Task UpdateWork_unchangedSynopsis_keepsItsSource()
    {
        var (_, workId) = await SeedBookWithWorkAsync();
        await using (var db = _factory.CreateDbContext())
        {
            (await db.Works.FirstAsync(w => w.Id == workId)).SetSynopsis("Written by a model.", SynopsisSource.Ai);
            await db.SaveChangesAsync();
        }

        await SaveSynopsisAsync(workId, "Written by a model.");

        await using var verify = _factory.CreateDbContext();
        var saved = await verify.Works.FirstAsync(w => w.Id == workId);
        Assert.Equal("Written by a model.", saved.Synopsis);
        Assert.Equal(SynopsisSource.Ai, saved.SynopsisSource);
    }
}
