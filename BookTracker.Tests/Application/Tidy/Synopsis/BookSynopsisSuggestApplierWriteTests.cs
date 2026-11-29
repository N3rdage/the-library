using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookTracker.Tests.Application.Tidy.Synopsis;

// Integration tests for the BookSynopsisSuggest applier, driven through
// AcceptTidyProposal, and the book-synopsis-suggest queries against the real
// database. Every seeded book has its own ISBN (the Isbn index is unique).
[Trait("Category", TestCategories.Integration)]
public class BookSynopsisSuggestApplierWriteTests
{
    private const string Text = "The first three Discworld novels about Death in one volume.";

    private readonly TestDbContextFactory _factory = new();

    // An omnibus of two works unless workTitles says otherwise.
    private async Task<int> SeedBookAsync(
        string title, string isbn, string[]? workTitles = null, string? synopsis = null,
        SynopsisSource source = SynopsisSource.OpenLibrary, DateTime? deletedAt = null)
    {
        await using var db = _factory.CreateDbContext();
        var works = (workTitles ?? ["Mort", "Reaper Man"])
            .Select(t => TestWorks.Work(t, Author.Create($"Pratchett {isbn} {t}")))
            .ToList();
        var book = TestBooks.Book(title, works: works, editions: [TestEditions.Edition(isbn: isbn)], deletedAt: deletedAt);
        if (synopsis is not null) book.SetSynopsis(synopsis, source);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return book.Id;
    }

    private async Task<int> SeedProposalAsync(int bookId, TidyProposalKind kind = TidyProposalKind.BookSynopsisSuggest)
    {
        await using var db = _factory.CreateDbContext();
        var run = new TidyRun(kind, DateTime.UtcNow, dollarLimit: 2.00m, bookLimit: 50);
        db.TidyRuns.Add(run);
        await db.SaveChangesAsync();
        var proposal = TidyProposal.Create(
            run.Id, kind, BookSynopsisSubject.Key(bookId), "The Death Trilogy", "", Text,
            BookSynopsisSuggestPayload.Serialize(new BookSynopsisSuggestPayload(bookId, Text)),
            SynopsisSuggestPayload.ModelKnowledgeNote, 60, DateTime.UtcNow);
        db.TidyProposals.Add(proposal);
        await db.SaveChangesAsync();
        return proposal.Id;
    }

    private Task<TidyDecisionResult> AcceptAsync(int proposalId) =>
        new AcceptTidyProposalHandler(_factory, [new BookSynopsisSuggestApplier(TestDispatcher.For(_factory))],
                NullLogger<AcceptTidyProposalHandler>.Instance)
            .HandleAsync(new AcceptTidyProposal(proposalId));

    private async Task<(string? Synopsis, SynopsisSource Source, TidyProposalState State)> ReadAsync(int bookId, int proposalId)
    {
        await using var db = _factory.CreateDbContext();
        var book = await db.Books.IgnoreQueryFilters().AsNoTracking().SingleAsync(b => b.Id == bookId);
        var proposal = await db.TidyProposals.AsNoTracking().SingleAsync(p => p.Id == proposalId);
        return (book.Synopsis, book.SynopsisSource, proposal.State);
    }

    private async Task RejectAsync(int proposalId)
    {
        await using var db = _factory.CreateDbContext();
        var proposal = await db.TidyProposals.SingleAsync(p => p.Id == proposalId);
        proposal.Reject(DateTime.UtcNow);
        await db.SaveChangesAsync();
    }

    private Task<IReadOnlyList<int>> CandidatesAsync() =>
        new GetBookSynopsisSuggestCandidatesHandler(_factory).HandleAsync(new GetBookSynopsisSuggestCandidates());

    private Task<BookSynopsisSuggestBook?> FactsAsync(int bookId) =>
        new GetBookSynopsisSuggestFactsHandler(_factory).HandleAsync(new GetBookSynopsisSuggestFacts(bookId));

    [Fact]
    public async Task Accept_bookStillWithoutASynopsis_setsTheTextAsAi()
    {
        var bookId = await SeedBookAsync("The Death Trilogy", "9780575043001");
        var proposalId = await SeedProposalAsync(bookId);

        var result = await AcceptAsync(proposalId);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal((Text, SynopsisSource.Ai, TidyProposalState.Accepted), await ReadAsync(bookId, proposalId));
    }

    [Theory]
    [InlineData(SynopsisSource.OpenLibrary, "9780575043018")]
    [InlineData(SynopsisSource.Manual, "9780575043025")]
    [InlineData(SynopsisSource.Ai, "9780575043032")]
    public async Task Accept_bookGainedASynopsisSince_isRefusedAndLeavesBothAlone(SynopsisSource source, string isbn)
    {
        var bookId = await SeedBookAsync("The Death Trilogy", isbn, synopsis: "Gained since.", source: source);
        var proposalId = await SeedProposalAsync(bookId);

        var result = await AcceptAsync(proposalId);

        Assert.False(result.Succeeded);
        Assert.Equal(SuggestBookSynopsisHandler.Gained, result.Error);
        Assert.Equal(("Gained since.", source, TidyProposalState.Waiting), await ReadAsync(bookId, proposalId));
    }

    [Fact]
    public async Task Accept_softDeletedBook_isRefusedAndTheProposalStaysWaiting()
    {
        var bookId = await SeedBookAsync("The Death Trilogy", "9780575043049", deletedAt: DateTime.UtcNow);
        var proposalId = await SeedProposalAsync(bookId);

        var result = await AcceptAsync(proposalId);

        Assert.False(result.Succeeded);
        Assert.Equal((null, SynopsisSource.None, TidyProposalState.Waiting), await ReadAsync(bookId, proposalId));
    }

    [Fact]
    public async Task SuggestCommand_goneBook_isNotFound() =>
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new SuggestBookSynopsisHandler(_factory).HandleAsync(new SuggestBookSynopsis(987654, Text)));

    [Fact]
    public async Task Candidates_areLiveParticularBooksWithNoSynopsis()
    {
        var omnibus = await SeedBookAsync("The Death Trilogy", "9780575043056");
        var retitled = await SeedBookAsync("Discworld: Mort (Collector's Edition)", "9780575043063", workTitles: ["Mort"]);
        var sameTitle = await SeedBookAsync("Eric", "9780575043070", workTitles: ["Eric"]);
        var sameTitleOtherCase = await SeedBookAsync(" sourcery ", "9780575043087", workTitles: ["Sourcery"]);
        var withSynopsis = await SeedBookAsync("The Witches Trilogy", "9780575043094", synopsis: "Catalogue.");
        var deleted = await SeedBookAsync("The Rincewind Trilogy", "9780575043100", deletedAt: DateTime.UtcNow);
        var noWorks = await SeedBookAsync("Empty", "9780575043117", workTitles: []);

        var candidates = await CandidatesAsync();

        Assert.Contains(omnibus, candidates);
        Assert.Contains(retitled, candidates);
        Assert.DoesNotContain(sameTitle, candidates);
        Assert.DoesNotContain(sameTitleOtherCase, candidates);
        Assert.DoesNotContain(withSynopsis, candidates);
        Assert.DoesNotContain(deleted, candidates);
        Assert.DoesNotContain(noWorks, candidates);
        Assert.Equal(candidates.Order(), candidates);
        Assert.Null(await FactsAsync(sameTitle));
        Assert.Null(await FactsAsync(deleted));
    }

    [Theory]
    [InlineData(false, "9780575043124")]
    [InlineData(true, "9780575043131")]
    public async Task ProposedBook_isNotACandidateInEitherQuery(bool rejected, string isbn)
    {
        var bookId = await SeedBookAsync("The Death Trilogy", isbn);
        var proposalId = await SeedProposalAsync(bookId);
        if (rejected) await RejectAsync(proposalId);

        Assert.DoesNotContain(bookId, await CandidatesAsync());
        Assert.Null(await FactsAsync(bookId));
    }

    [Fact]
    public async Task ProposalOfAnotherKind_doesNotHideTheBook()
    {
        var bookId = await SeedBookAsync("The Death Trilogy", "9780575043148");
        var proposalId = await SeedProposalAsync(bookId, TidyProposalKind.BookGenres);
        await RejectAsync(proposalId);

        Assert.Contains(bookId, await CandidatesAsync());
        Assert.NotNull(await FactsAsync(bookId));
    }

    [Fact]
    public async Task FactsQuery_carriesWhatTheLibraryHolds()
    {
        int bookId;
        await using (var db = _factory.CreateDbContext())
        {
            var series = Series.Create("Discworld", "Terry Pratchett", SeriesType.Series, null, null);
            var pratchett = Author.Create("Terry Pratchett");
            var mort = TestWorks.Work("Mort", pratchett, firstPublishedDate: new DateOnly(1987, 11, 12));
            var reaper = TestWorks.Work("Reaper Man", pratchett);
            var book = TestBooks.Book("The Death Trilogy", series: series, seriesOrder: 2, works: [mort, reaper],
                editions:
                [
                    TestEditions.Edition(isbn: "9780575043155", format: BookFormat.Hardcover, publisher: new Publisher { Name = "Gollancz" }),
                    TestEditions.Edition(isbn: "9780575043162", format: BookFormat.TradePaperback),
                ]);
            db.Books.Add(book);
            await db.SaveChangesAsync();
            bookId = book.Id;
        }

        var facts = await FactsAsync(bookId);

        Assert.NotNull(facts);
        Assert.Equal("The Death Trilogy", facts.Title);
        Assert.Equal(2, facts.WorkCount);
        Assert.Equal(["Mort", "Reaper Man"], facts.Works.Select(w => w.Title));
        Assert.Equal(["Terry Pratchett"], facts.Works[0].Authors);
        Assert.Equal(1987, facts.Works[0].FirstPublishedYear);
        Assert.Null(facts.Works[1].FirstPublishedYear);
        Assert.Equal("Discworld", facts.SeriesName);
        Assert.Equal("2", facts.SeriesPosition);
        Assert.Equal(["Gollancz"], facts.Publishers);
        Assert.Equal(["Hardcover", "TradePaperback"], facts.Formats);
        Assert.Null(await FactsAsync(987654));
    }

    [Fact]
    public async Task FactsQuery_sendsAtMostTheFirstWorksOfALargeAnthology()
    {
        var titles = Enumerable.Range(1, BookSynopsisSuggestBook.MaxWorks + 3).Select(i => $"Story {i}").ToArray();
        var bookId = await SeedBookAsync("Anthology", "9780575043179", workTitles: titles);

        var facts = await FactsAsync(bookId);

        Assert.NotNull(facts);
        Assert.Equal(titles.Length, facts.WorkCount);
        Assert.Equal(BookSynopsisSuggestBook.MaxWorks, facts.Works.Count);
    }
}
