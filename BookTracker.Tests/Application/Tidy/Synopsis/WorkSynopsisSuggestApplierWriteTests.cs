using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Application.Works;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookTracker.Tests.Application.Tidy.Synopsis;

// Integration tests for the WorkSynopsisSuggest applier, driven through
// AcceptTidyProposal, and the synopsis-suggest queries against the real
// database. Every seeded book has its own ISBN (the Isbn index is unique).
[Trait("Category", TestCategories.Integration)]
public class WorkSynopsisSuggestApplierWriteTests
{
    private const string Text = "Death takes an apprentice.";

    private readonly TestDbContextFactory _factory = new();

    private async Task<(int BookId, int WorkId)> SeedBookAsync(
        string title, string isbn, string? synopsis = null, SynopsisSource source = SynopsisSource.OpenLibrary,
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

    private async Task<int> SeedProposalAsync(int workId, string text = Text)
    {
        await using var db = _factory.CreateDbContext();
        var run = new TidyRun(TidyProposalKind.WorkSynopsisSuggest, DateTime.UtcNow, dollarLimit: 2.00m, bookLimit: 50);
        db.TidyRuns.Add(run);
        await db.SaveChangesAsync();
        var proposal = TidyProposal.Create(
            run.Id, TidyProposalKind.WorkSynopsisSuggest, SynopsisLookupSubject.Key(workId), "Mort", "", text,
            SynopsisSuggestPayload.Serialize(new SynopsisSuggestPayload(workId, text)),
            SynopsisSuggestPayload.ModelKnowledgeNote, 60, DateTime.UtcNow);
        db.TidyProposals.Add(proposal);
        await db.SaveChangesAsync();
        return proposal.Id;
    }

    private Task<TidyDecisionResult> AcceptAsync(int proposalId) =>
        new AcceptTidyProposalHandler(_factory, [new WorkSynopsisSuggestApplier(TestDispatcher.For(_factory))],
                NullLogger<AcceptTidyProposalHandler>.Instance)
            .HandleAsync(new AcceptTidyProposal(proposalId));

    private async Task<(string? Synopsis, SynopsisSource Source, TidyProposalState State)> ReadAsync(int workId, int proposalId)
    {
        await using var db = _factory.CreateDbContext();
        var work = await db.Works.AsNoTracking().SingleAsync(w => w.Id == workId);
        var proposal = await db.TidyProposals.AsNoTracking().SingleAsync(p => p.Id == proposalId);
        return (work.Synopsis, work.SynopsisSource, proposal.State);
    }

    private async Task RejectAsync(int proposalId)
    {
        await using var db = _factory.CreateDbContext();
        var proposal = await db.TidyProposals.SingleAsync(p => p.Id == proposalId);
        proposal.Reject(DateTime.UtcNow);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Accept_workStillWithoutASynopsis_setsTheTextAsAi()
    {
        var (_, workId) = await SeedBookAsync("Mort", "9780575042001");
        var proposalId = await SeedProposalAsync(workId);

        var result = await AcceptAsync(proposalId);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal((Text, SynopsisSource.Ai, TidyProposalState.Accepted), await ReadAsync(workId, proposalId));
    }

    [Theory]
    [InlineData(SynopsisSource.OpenLibrary, "9780575042018")]
    [InlineData(SynopsisSource.Manual, "9780575042025")]
    [InlineData(SynopsisSource.Ai, "9780575042032")]
    public async Task Accept_workGainedASynopsisSince_isRefusedAndLeavesBothAlone(SynopsisSource source, string isbn)
    {
        var (_, workId) = await SeedBookAsync("Mort", isbn, synopsis: "Gained since.", source: source);
        var proposalId = await SeedProposalAsync(workId);

        var result = await AcceptAsync(proposalId);

        Assert.False(result.Succeeded);
        Assert.Equal(SuggestWorkSynopsisHandler.Gained, result.Error);
        Assert.Equal(("Gained since.", source, TidyProposalState.Waiting), await ReadAsync(workId, proposalId));
    }

    [Fact]
    public async Task SuggestCommand_goneWork_isNotFound() =>
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new SuggestWorkSynopsisHandler(_factory).HandleAsync(new SuggestWorkSynopsis(987654, Text)));

    [Fact]
    public async Task Candidates_areLiveWorksWithNoSynopsisWithTheirFirstLiveBook()
    {
        var (_, none) = await SeedBookAsync("Mort", "9780575042049");
        var (_, catalogue) = await SeedBookAsync("Eric", "9780575042056", synopsis: "Catalogue.");
        var (_, manual) = await SeedBookAsync("Sourcery", "9780575042063", synopsis: "Mine.", source: SynopsisSource.Manual);
        var (_, deleted) = await SeedBookAsync("Pyramids", "9780575042070", deletedAt: DateTime.UtcNow);

        // A second live book containing the no-synopsis work, with a higher id.
        int firstBookId;
        await using (var db = _factory.CreateDbContext())
        {
            firstBookId = await db.Books.AsNoTracking().Where(b => b.Title == "Mort").Select(b => b.Id).SingleAsync();
            var work = await db.Works.Include(w => w.BookWorks).SingleAsync(w => w.Id == none);
            var omnibus = TestBooks.Book("Omnibus", editions: [TestEditions.Edition(isbn: "9780575042087")]);
            db.Books.Add(omnibus);
            work.AppearsIn(omnibus);
            await db.SaveChangesAsync();
        }

        var candidates = await new GetSynopsisSuggestCandidatesHandler(_factory).HandleAsync(new GetSynopsisSuggestCandidates());

        var only = Assert.Single(candidates);
        Assert.Equal(new SynopsisSuggestCandidate(none, firstBookId), only);
        Assert.DoesNotContain(candidates, c => c.WorkId == catalogue || c.WorkId == manual || c.WorkId == deleted);
    }

    [Theory]
    [InlineData(false, "9780575042094")]
    [InlineData(true, "9780575042100")]
    public async Task ProposedWork_isNotACandidateInEitherQuery(bool rejected, string isbn)
    {
        var (bookId, workId) = await SeedBookAsync("Mort", isbn);
        var proposalId = await SeedProposalAsync(workId);
        if (rejected) await RejectAsync(proposalId);

        var candidates = await new GetSynopsisSuggestCandidatesHandler(_factory).HandleAsync(new GetSynopsisSuggestCandidates());
        var book = await new GetBookSynopsisSuggestHandler(_factory).HandleAsync(new GetBookSynopsisSuggest(bookId));

        Assert.DoesNotContain(candidates, c => c.WorkId == workId);
        Assert.NotNull(book);
        Assert.Empty(book.Works);
    }

    [Fact]
    public async Task ProposalOfAnotherKind_doesNotHideTheWork()
    {
        var (bookId, workId) = await SeedBookAsync("Mort", "9780575042117");
        await using (var db = _factory.CreateDbContext())
        {
            var run = new TidyRun(TidyProposalKind.WorkSynopsisLookup, DateTime.UtcNow, dollarLimit: 2.00m, bookLimit: 50);
            db.TidyRuns.Add(run);
            await db.SaveChangesAsync();
            var proposal = TidyProposal.Create(
                run.Id, TidyProposalKind.WorkSynopsisLookup, SynopsisLookupSubject.Key(workId), "Mort", "", Text,
                SynopsisLookupPayload.Serialize(new SynopsisLookupPayload(workId, Text, SynopsisSource.OpenLibrary)),
                "A reason.", 90, DateTime.UtcNow);
            db.TidyProposals.Add(proposal);
            await db.SaveChangesAsync();
            proposal.Reject(DateTime.UtcNow);
            await db.SaveChangesAsync();
        }

        var candidates = await new GetSynopsisSuggestCandidatesHandler(_factory).HandleAsync(new GetSynopsisSuggestCandidates());
        var book = await new GetBookSynopsisSuggestHandler(_factory).HandleAsync(new GetBookSynopsisSuggest(bookId));

        Assert.Contains(candidates, c => c.WorkId == workId);
        Assert.NotNull(book);
        Assert.Equal(workId, Assert.Single(book.Works).WorkId);
    }

    [Fact]
    public async Task WorkWithoutAProposal_isStillACandidateInBothQueries()
    {
        var (bookId, workId) = await SeedBookAsync("Mort", "9780575042124");
        var (_, otherWorkId) = await SeedBookAsync("Eric", "9780575042131");
        await SeedProposalAsync(otherWorkId);

        var candidates = await new GetSynopsisSuggestCandidatesHandler(_factory).HandleAsync(new GetSynopsisSuggestCandidates());
        var book = await new GetBookSynopsisSuggestHandler(_factory).HandleAsync(new GetBookSynopsisSuggest(bookId));

        Assert.Contains(candidates, c => c.WorkId == workId);
        Assert.DoesNotContain(candidates, c => c.WorkId == otherWorkId);
        Assert.NotNull(book);
        Assert.Equal(workId, Assert.Single(book.Works).WorkId);
    }

    [Fact]
    public async Task BookQuery_carriesTheFactsTheLibraryHolds()
    {
        int bookId, workId;
        await using (var db = _factory.CreateDbContext())
        {
            var fantasy = Genre.Create("Fantasy");
            var humour = Genre.Create("Humour");
            db.Genres.AddRange(humour, fantasy);
            var series = Series.Create("Discworld", "Terry Pratchett", SeriesType.Series, null, null);
            var work = TestWorks.Work("Mort", Author.Create("Terry Pratchett"), subtitle: "A Discworld Novel",
                firstPublishedDate: new DateOnly(1987, 11, 12), genres: [humour, fantasy]);
            var book = TestBooks.Book("Mort", series: series, seriesOrder: 4, works: [work],
                editions: [TestEditions.Edition(isbn: "9780575042148")]);
            db.Books.Add(book);
            await db.SaveChangesAsync();
            (bookId, workId) = (book.Id, work.Id);
        }

        var result = await new GetBookSynopsisSuggestHandler(_factory).HandleAsync(new GetBookSynopsisSuggest(bookId));

        Assert.NotNull(result);
        Assert.Equal("Mort", result.Title);
        var work2 = Assert.Single(result.Works);
        Assert.Equal(workId, work2.WorkId);
        Assert.Equal("Mort", work2.Title);
        Assert.Equal("A Discworld Novel", work2.Subtitle);
        Assert.Equal(["Terry Pratchett"], work2.Authors);
        Assert.Equal(1987, work2.FirstPublishedYear);
        Assert.Equal("Discworld", work2.SeriesName);
        Assert.Equal("4", work2.SeriesPosition);
        Assert.Equal(["Fantasy", "Humour"], work2.Genres);
        Assert.Null(await new GetBookSynopsisSuggestHandler(_factory).HandleAsync(new GetBookSynopsisSuggest(987654)));
    }

    [Fact]
    public async Task BookQuery_leavesOutWorksWithASynopsisAndWorksWhoseFirstBookIsAnother()
    {
        var (firstBookId, sharedWorkId) = await SeedBookAsync("Mort", "9780575042155");
        int laterBookId, ownWorkId, coveredWorkId;
        await using (var db = _factory.CreateDbContext())
        {
            var shared = await db.Works.Include(w => w.BookWorks).SingleAsync(w => w.Id == sharedWorkId);
            var own = TestWorks.Work("Eric", Author.Create("Pratchett Eric"));
            var covered = TestWorks.Work("Sourcery", Author.Create("Pratchett Sourcery"));
            covered.SetSynopsis("Catalogue.", SynopsisSource.Trove);
            var omnibus = TestBooks.Book("Omnibus", works: [own, covered], editions: [TestEditions.Edition(isbn: "9780575042162")]);
            db.Books.Add(omnibus);
            shared.AppearsIn(omnibus);
            await db.SaveChangesAsync();
            (laterBookId, ownWorkId, coveredWorkId) = (omnibus.Id, own.Id, covered.Id);
        }

        var later = await new GetBookSynopsisSuggestHandler(_factory).HandleAsync(new GetBookSynopsisSuggest(laterBookId));
        var first = await new GetBookSynopsisSuggestHandler(_factory).HandleAsync(new GetBookSynopsisSuggest(firstBookId));

        Assert.NotNull(later);
        Assert.Equal(ownWorkId, Assert.Single(later.Works).WorkId);
        Assert.DoesNotContain(later.Works, w => w.WorkId == coveredWorkId || w.WorkId == sharedWorkId);
        Assert.NotNull(first);
        Assert.Equal(sharedWorkId, Assert.Single(first.Works).WorkId);
    }
}
