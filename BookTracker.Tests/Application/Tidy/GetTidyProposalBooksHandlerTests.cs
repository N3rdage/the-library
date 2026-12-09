using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Covers;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Application.Tidy.Works;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests.Application.Tidy;

// Integration tests for the Tidy-up page's book summaries: which proposal
// subjects resolve to a book, and the shape and order of what comes back.
[Trait("Category", TestCategories.Integration)]
public class GetTidyProposalBooksHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private static readonly DateTime Started = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);

    private async Task<List<TidyProposalBook>> QueryAsync(TidyProposalKind? kind = null, TidyProposalState? state = null)
    {
        var handler = new GetTidyProposalBooksHandler(_factory);
        return [.. await handler.HandleAsync(new GetTidyProposalBooks(kind, state))];
    }

    private async Task<int> SeedRunAsync()
    {
        await using var db = _factory.CreateDbContext();
        var run = new TidyRun(TidyProposalKind.BookGenres, Started, 2.00m, bookLimit: 50);
        db.TidyRuns.Add(run);
        await db.SaveChangesAsync();
        return run.Id;
    }

    private async Task<int> SeedProposalAsync(
        int runId, TidyProposalKind kind, string subjectKey, string label = "Subject",
        TidyProposalState state = TidyProposalState.Waiting)
    {
        await using var db = _factory.CreateDbContext();
        var proposal = TidyProposal.Create(runId, kind, subjectKey, label, "Before", "After", "{}", "A reason.", 70, Started);
        if (state == TidyProposalState.Accepted) proposal.Accept(Started.AddHours(1));
        db.TidyProposals.Add(proposal);
        await db.SaveChangesAsync();
        return proposal.Id;
    }

    private async Task<(int BookId, int WorkId, int EditionId)> SeedBookAsync(
        string title, string workTitle, params string[] authors)
    {
        await using var db = _factory.CreateDbContext();
        var book = Book.Create(title, BookCategory.Fiction, BookStatus.Unread, 0, null, "https://covers.example/" + title + ".jpg");
        var work = Work.Create(book, workTitle, null, null, DatePrecision.Day, [.. authors.Select(Author.Create)]);
        var edition = book.AddEdition(null, BookFormat.Hardcover, null, null, DatePrecision.Day, null, null, BookCondition.Fine);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return (book.Id, work.Id, edition.Id);
    }

    [Fact]
    public async Task A_book_key_gives_that_books_summary()
    {
        var run = await SeedRunAsync();
        var (bookId, _, _) = await SeedBookAsync("Quill Harbour", "Quill Harbour", "Ada Fenwick");
        var proposalId = await SeedProposalAsync(run, TidyProposalKind.BookGenres, BookGenresSubject.Key(bookId));

        var books = await QueryAsync();

        var summary = Assert.Single(books);
        Assert.Equal(bookId, summary.BookId);
        Assert.Equal("Quill Harbour", summary.Title);
        Assert.Equal("https://covers.example/Quill Harbour.jpg", summary.CoverUrl);
        Assert.Equal(["Ada Fenwick"], summary.Authors);
        Assert.Equal([proposalId], summary.ProposalIds);
    }

    [Fact]
    public async Task Missing_works_keys_give_their_books_summary()
    {
        var run = await SeedRunAsync();
        var (bookId, _, _) = await SeedBookAsync("Reed Anthology", "Reed Anthology", "Lu Marsh");
        var first = await SeedProposalAsync(run, TidyProposalKind.MissingWorks, MissingWorksSubject.Key(bookId, "Story One"), "Reed Anthology");
        var second = await SeedProposalAsync(run, TidyProposalKind.MissingWorks, MissingWorksSubject.Key(bookId, "Story Two"), "Reed Anthology");

        var summary = Assert.Single(await QueryAsync());

        Assert.Equal(bookId, summary.BookId);
        Assert.Equal([first, second], summary.ProposalIds);
    }

    [Fact]
    public async Task An_edition_key_gives_its_books_summary()
    {
        var run = await SeedRunAsync();
        var (bookId, _, editionId) = await SeedBookAsync("Lantern Row", "Lantern Row", "Bo Marlow");
        await SeedProposalAsync(run, TidyProposalKind.Cover, CoverSubject.Key(editionId));

        var summary = Assert.Single(await QueryAsync());

        Assert.Equal(bookId, summary.BookId);
    }

    [Fact]
    public async Task A_work_key_gives_the_lowest_id_book_holding_the_work()
    {
        var run = await SeedRunAsync();
        var (firstBookId, workId, _) = await SeedBookAsync("Salt Ledger", "Salt Ledger", "Cy Torrance");
        await using (var db = _factory.CreateDbContext())
        {
            var work = await db.Works.SingleAsync(w => w.Id == workId);
            var second = Book.Create("Salt Ledger Omnibus", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
            work.AppearsIn(second);
            db.Books.Add(second);
            await db.SaveChangesAsync();
        }
        await SeedProposalAsync(run, TidyProposalKind.WorkSynopsisTidy, SynopsisLookupSubject.Key(workId));

        var summary = Assert.Single(await QueryAsync());

        Assert.Equal(firstBookId, summary.BookId);
    }

    [Theory]
    [InlineData(TidyProposalKind.GenreMerge)]
    [InlineData(TidyProposalKind.GenreRename)]
    public async Task A_genre_key_has_no_summary(TidyProposalKind kind)
    {
        var run = await SeedRunAsync();
        await SeedBookAsync("Marsh Light", "Marsh Light", "Di Alder");
        await SeedProposalAsync(run, kind, GenreSubject.Key(1));

        Assert.Empty(await QueryAsync());
    }

    [Fact]
    public async Task Two_proposals_on_one_book_give_one_summary_with_both_ids()
    {
        var run = await SeedRunAsync();
        var (bookId, _, _) = await SeedBookAsync("Ember Court", "Ember Court", "Eli Voss");
        var first = await SeedProposalAsync(run, TidyProposalKind.BookGenres, BookGenresSubject.Key(bookId), "Ember Court");
        var second = await SeedProposalAsync(run, TidyProposalKind.BookSynopsisSuggest, BookSynopsisSubject.Key(bookId), "Ember Court");

        var summary = Assert.Single(await QueryAsync());

        Assert.Equal([first, second], summary.ProposalIds);
    }

    [Fact]
    public async Task A_deleted_book_has_no_summary()
    {
        var run = await SeedRunAsync();
        var (bookId, _, _) = await SeedBookAsync("Faded Ledger", "Faded Ledger", "Fay Orchard");
        await SeedProposalAsync(run, TidyProposalKind.BookGenres, BookGenresSubject.Key(bookId));
        await using (var db = _factory.CreateDbContext())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Books SET DeletedAt = SYSUTCDATETIME() WHERE Id = {bookId}");
        }

        Assert.Empty(await QueryAsync());
    }

    [Fact]
    public async Task Works_and_authors_come_in_their_stored_order()
    {
        var run = await SeedRunAsync();
        int bookId;
        await using (var db = _factory.CreateDbContext())
        {
            var book = Book.Create("Twin Tales", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
            // One Author row shared by both works (names are unique), so the
            // book's author list must not repeat it.
            var gus = Author.Create("Gus Pell");
            Work.Create(book, "Second Voice", null, null, DatePrecision.Day, [gus, Author.Create("Hana Quince")]);
            Work.Create(book, "Third Voice", null, null, DatePrecision.Day, [gus]);
            db.Books.Add(book);
            await db.SaveChangesAsync();
            bookId = book.Id;
        }
        await SeedProposalAsync(run, TidyProposalKind.MissingWorks, MissingWorksSubject.Key(bookId, "Fourth Voice"));

        var summary = Assert.Single(await QueryAsync());

        Assert.Equal(["Second Voice", "Third Voice"], summary.Works.Select(w => w.Title));
        Assert.Equal(["Gus Pell", "Hana Quince"], summary.Works[0].Authors);
        Assert.Equal(["Gus Pell", "Hana Quince"], summary.Authors);
    }

    [Fact]
    public async Task Books_follow_the_first_appearance_in_proposal_order()
    {
        var run = await SeedRunAsync();
        var (firstId, _, _) = await SeedBookAsync("Alpha Book", "Alpha Book", "Ira Cole");
        var (secondId, _, _) = await SeedBookAsync("Beta Book", "Beta Book", "Jo Dunmore");
        // Label order decides: "A" before "B", though the second book was seeded first here.
        await SeedProposalAsync(run, TidyProposalKind.BookGenres, BookGenresSubject.Key(secondId), "B label");
        await SeedProposalAsync(run, TidyProposalKind.BookGenres, BookGenresSubject.Key(firstId), "A label");

        var books = await QueryAsync();

        Assert.Equal([firstId, secondId], books.Select(b => b.BookId));
    }

    [Fact]
    public async Task The_kind_and_state_filters_apply_as_for_the_proposal_list()
    {
        var run = await SeedRunAsync();
        var (bookId, _, editionId) = await SeedBookAsync("Filter Fable", "Filter Fable", "Kai Lorne");
        var genres = await SeedProposalAsync(run, TidyProposalKind.BookGenres, BookGenresSubject.Key(bookId));
        var cover = await SeedProposalAsync(run, TidyProposalKind.Cover, CoverSubject.Key(editionId), state: TidyProposalState.Accepted);

        var byKind = Assert.Single(await QueryAsync(kind: TidyProposalKind.Cover));
        var byState = Assert.Single(await QueryAsync(state: TidyProposalState.Waiting));
        var none = await QueryAsync(kind: TidyProposalKind.MissingWorks);

        Assert.Equal([cover], byKind.ProposalIds);
        Assert.Equal([genres], byState.ProposalIds);
        Assert.Empty(none);
    }
}
