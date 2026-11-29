using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Application.Works;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookTracker.Tests.Application.Tidy.Synopsis;

// Integration tests for the WorkSynopsisTidy applier, driven through
// AcceptTidyProposal, and the synopsis-tidy queries against the real
// database. Every seeded book has its own ISBN (the Isbn index is unique).
[Trait("Category", TestCategories.Integration)]
public class WorkSynopsisTidyApplierWriteTests
{
    private const string Messy = "\"A triumph!\" — The Times. Death takes an apprentice.";
    private const string Clean = "Death takes an apprentice.";

    private readonly TestDbContextFactory _factory = new();

    private async Task<(int BookId, int WorkId)> SeedBookAsync(
        string title, string isbn, string? synopsis = Messy, SynopsisSource source = SynopsisSource.OpenLibrary,
        DateTime? deletedAt = null)
    {
        await using var db = _factory.CreateDbContext();
        var work = TestWorks.Work(title, Author.Create("Pratchett " + title));
        if (synopsis is not null) work.SetSynopsis(synopsis, source);
        var book = TestBooks.Book(title, works: [work], editions: [TestEditions.Edition(isbn: isbn)], deletedAt: deletedAt);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return (book.Id, work.Id);
    }

    private async Task<int> SeedProposalAsync(int workId, string before = Messy, string text = Clean)
    {
        await using var db = _factory.CreateDbContext();
        var run = new TidyRun(TidyProposalKind.WorkSynopsisTidy, DateTime.UtcNow, dollarLimit: 2.00m, bookLimit: 50);
        db.TidyRuns.Add(run);
        await db.SaveChangesAsync();
        var proposal = TidyProposal.Create(
            run.Id, TidyProposalKind.WorkSynopsisTidy, SynopsisLookupSubject.Key(workId), "Mort", before, text,
            SynopsisTidyPayload.Serialize(new SynopsisTidyPayload(workId, before, text)),
            "A reason.", 70, DateTime.UtcNow);
        db.TidyProposals.Add(proposal);
        await db.SaveChangesAsync();
        return proposal.Id;
    }

    private Task<TidyDecisionResult> AcceptAsync(int proposalId) =>
        new AcceptTidyProposalHandler(_factory, [new WorkSynopsisTidyApplier(TestDispatcher.For(_factory))],
                NullLogger<AcceptTidyProposalHandler>.Instance)
            .HandleAsync(new AcceptTidyProposal(proposalId));

    private async Task<(string? Synopsis, SynopsisSource Source, TidyProposalState State)> ReadAsync(int workId, int proposalId)
    {
        await using var db = _factory.CreateDbContext();
        var work = await db.Works.AsNoTracking().SingleAsync(w => w.Id == workId);
        var proposal = await db.TidyProposals.AsNoTracking().SingleAsync(p => p.Id == proposalId);
        return (work.Synopsis, work.SynopsisSource, proposal.State);
    }

    [Fact]
    public async Task Accept_unchangedCatalogueText_setsTheTidiedTextAsAi()
    {
        var (_, workId) = await SeedBookAsync("Mort", "9780575041714", source: SynopsisSource.GoogleBooks);
        var proposalId = await SeedProposalAsync(workId);

        var result = await AcceptAsync(proposalId);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal((Clean, SynopsisSource.Ai, TidyProposalState.Accepted), await ReadAsync(workId, proposalId));
    }

    [Fact]
    public async Task Accept_textEditedSince_isRefusedAndLeavesBothAlone()
    {
        var (_, workId) = await SeedBookAsync("Mort", "9780575041721", synopsis: "Death takes an apprentice, edited.");
        var proposalId = await SeedProposalAsync(workId);

        var result = await AcceptAsync(proposalId);

        Assert.False(result.Succeeded);
        Assert.Equal(TidyWorkSynopsisHandler.Changed, result.Error);
        Assert.Equal(("Death takes an apprentice, edited.", SynopsisSource.OpenLibrary, TidyProposalState.Waiting),
            await ReadAsync(workId, proposalId));
    }

    [Theory]
    [InlineData(SynopsisSource.Manual)]
    [InlineData(SynopsisSource.Ai)]
    public async Task Accept_sameTextNowHandTypedOrAi_isRefused(SynopsisSource source)
    {
        var (_, workId) = await SeedBookAsync("Mort", "9780575041738", source: source);
        var proposalId = await SeedProposalAsync(workId);

        var result = await AcceptAsync(proposalId);

        Assert.False(result.Succeeded);
        Assert.Equal("Only a synopsis from Open Library, Google Books or Trove can be tidied.", result.Error);
        Assert.Equal((Messy, source, TidyProposalState.Waiting), await ReadAsync(workId, proposalId));
    }

    [Fact]
    public async Task TidyCommand_goneWork_isNotFound() =>
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new TidyWorkSynopsisHandler(_factory).HandleAsync(new TidyWorkSynopsis(987654, Messy, Clean)));

    [Fact]
    public async Task Candidates_areLiveCatalogueWorksWithTheirFirstLiveBook()
    {
        var (_, catalogue) = await SeedBookAsync("Mort", "9780575041745");
        var (_, manual) = await SeedBookAsync("Eric", "9780575041752", source: SynopsisSource.Manual);
        var (_, none) = await SeedBookAsync("Sourcery", "9780575041769", synopsis: null);
        var (_, deleted) = await SeedBookAsync("Pyramids", "9780575041776", deletedAt: DateTime.UtcNow);

        // A second live book containing the catalogue work, with a higher id.
        int firstBookId;
        await using (var db = _factory.CreateDbContext())
        {
            firstBookId = await db.Books.AsNoTracking().Where(b => b.Title == "Mort").Select(b => b.Id).SingleAsync();
            var work = await db.Works.Include(w => w.BookWorks).SingleAsync(w => w.Id == catalogue);
            var omnibus = TestBooks.Book("Omnibus", editions: [TestEditions.Edition(isbn: "9780575041783")]);
            db.Books.Add(omnibus);
            work.AppearsIn(omnibus);
            await db.SaveChangesAsync();
        }

        var candidates = await new GetSynopsisTidyCandidatesHandler(_factory).HandleAsync(new GetSynopsisTidyCandidates());

        var only = Assert.Single(candidates);
        Assert.Equal(new SynopsisTidyCandidate(catalogue, firstBookId, Messy), only);
        Assert.DoesNotContain(candidates, c => c.WorkId == manual || c.WorkId == none || c.WorkId == deleted);
    }

    private async Task RejectAsync(int proposalId)
    {
        await using var db = _factory.CreateDbContext();
        var proposal = await db.TidyProposals.SingleAsync(p => p.Id == proposalId);
        proposal.Reject(DateTime.UtcNow);
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(false, "9780575041800")]
    [InlineData(true, "9780575041817")]
    public async Task ProposedWork_isNotACandidateInEitherQuery(bool rejected, string isbn)
    {
        var (bookId, workId) = await SeedBookAsync("Mort", isbn);
        var proposalId = await SeedProposalAsync(workId);
        if (rejected) await RejectAsync(proposalId);

        var candidates = await new GetSynopsisTidyCandidatesHandler(_factory).HandleAsync(new GetSynopsisTidyCandidates());
        var book = await new GetBookSynopsisTidyHandler(_factory).HandleAsync(new GetBookSynopsisTidy(bookId));

        Assert.DoesNotContain(candidates, c => c.WorkId == workId);
        Assert.NotNull(book);
        Assert.Empty(book.Works);
    }

    [Fact]
    public async Task WorkWithoutAProposal_isStillACandidateInBothQueries()
    {
        var (bookId, workId) = await SeedBookAsync("Mort", "9780575041824");
        var (_, otherWorkId) = await SeedBookAsync("Eric", "9780575041831");
        await SeedProposalAsync(otherWorkId);

        var candidates = await new GetSynopsisTidyCandidatesHandler(_factory).HandleAsync(new GetSynopsisTidyCandidates());
        var book = await new GetBookSynopsisTidyHandler(_factory).HandleAsync(new GetBookSynopsisTidy(bookId));

        Assert.Contains(candidates, c => c.WorkId == workId);
        Assert.DoesNotContain(candidates, c => c.WorkId == otherWorkId);
        Assert.NotNull(book);
        Assert.Equal(workId, Assert.Single(book.Works).WorkId);
    }

    [Fact]
    public async Task BookQuery_listsOnlyCatalogueWorksWhoseFirstBookItIs()
    {
        var (bookId, workId) = await SeedBookAsync("Mort", "9780575041790");

        var book = await new GetBookSynopsisTidyHandler(_factory).HandleAsync(new GetBookSynopsisTidy(bookId));

        Assert.NotNull(book);
        var work = Assert.Single(book.Works);
        Assert.Equal(new BookSynopsisTidyWork(workId, "Mort", "Pratchett Mort", Messy, SynopsisSource.OpenLibrary), work);
        Assert.Null(await new GetBookSynopsisTidyHandler(_factory).HandleAsync(new GetBookSynopsisTidy(987654)));
    }
}
