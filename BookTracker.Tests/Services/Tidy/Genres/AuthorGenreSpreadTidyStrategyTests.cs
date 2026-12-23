using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Data.Models;
using BookTracker.Tests.Application.Tidy.Genres;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy.Genres;
using NSubstitute;

namespace BookTracker.Tests.Services.Tidy.Genres;

// Unit tests for the AuthorGenreSpread strategy with the dispatcher faked, and
// for its agreement with the BookGenres strategy.
[Trait("Category", TestCategories.Unit)]
public class AuthorGenreSpreadTidyStrategyTests
{
    private const int Mystery = AuthorGenreSpreadRulesTests.Mystery;
    private const int Procedural = AuthorGenreSpreadRulesTests.Procedural;
    private const int Cozy = AuthorGenreSpreadRulesTests.Cozy;

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly AuthorGenreSpreadTidyStrategy _strategy;

    public AuthorGenreSpreadTidyStrategyTests()
    {
        _dispatcher.Query(Arg.Any<GetTidyGenreTaxonomy>(), Arg.Any<CancellationToken>())
            .Returns(AuthorGenreSpreadRulesTests.Taxonomy.Values.ToList());
        _strategy = new AuthorGenreSpreadTidyStrategy(_dispatcher);
    }

    private void StubRows(params AuthorWorkRow[] rows) =>
        _dispatcher.Query(Arg.Any<GetAuthorWorkGenres>(), Arg.Any<CancellationToken>()).Returns(rows);

    private void StubWaiting(TidyProposalKind kind, params int[] bookIds) =>
        _dispatcher.Query(Arg.Is<GetBookIdsWithWaitingProposal>(q => q.Kind == kind), Arg.Any<CancellationToken>())
            .Returns(bookIds.ToHashSet());

    private void StubRecorded(params string[] subjectKeys) =>
        _dispatcher.Query(Arg.Any<GetTidyProposalSubjectKeys>(), Arg.Any<CancellationToken>())
            .Returns(subjectKeys.ToHashSet());

    private static AuthorWorkRow Row(int workId, params int[] genres) => AuthorGenreSpreadRulesTests.Row(workId, 7, genres);

    [Fact]
    public void Kind_isAuthorGenreSpread() => Assert.Equal(TidyProposalKind.AuthorGenreSpread, _strategy.Kind);

    [Fact]
    public async Task GetBookIds_returnsTheBooksHoldingAFinding_byId()
    {
        StubRows(Row(3, Procedural), Row(1, Procedural), Row(2, Procedural), AuthorGenreSpreadRulesTests.Row(4, 8, Cozy));

        Assert.Equal([10, 20, 30], await _strategy.GetBookIdsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Examine_proposesTheRemoval_withAReasonThatSaysWhatWasFound()
    {
        StubRows(Row(1, Mystery, Procedural), Row(2, Procedural), Row(3, Procedural));

        var proposal = Assert.Single(await _strategy.ExamineAsync(10, CancellationToken.None));

        Assert.Equal(TidyProposalKind.AuthorGenreSpread, proposal.Kind);
        Assert.Equal("book:10:work:1:genre:2", proposal.SubjectKey);
        Assert.Equal("Book 1", proposal.SubjectLabel);
        Assert.Equal("Mystery, Police Procedural", proposal.CurrentValue);
        Assert.Equal("Mystery", proposal.ProposedValue);
        Assert.Equal("""{"bookId":10,"workId":1,"genreId":2}""", proposal.Payload);
        Assert.Equal("Police Procedural is on all 3 of Author 7's works.", proposal.Reason);
    }

    [Fact]
    public async Task Examine_whenTheRemovalLeavesNoGenre_saysSo_andProposesNoGenres()
    {
        StubRows(Row(1, Procedural), Row(2, Procedural), Row(3, Procedural));

        var proposal = Assert.Single(await _strategy.ExamineAsync(10, CancellationToken.None));

        Assert.Equal("No genres", proposal.ProposedValue);
        Assert.Equal("Police Procedural is on all 3 of Author 7's works. Removing it leaves this work with no genre.", proposal.Reason);
    }

    [Fact]
    public async Task Examine_aBookOfSeveralWorks_labelsTheCardWithTheWork()
    {
        StubRows(Row(1, Procedural) with { BookWorkCount = 2 }, Row(2, Procedural), Row(3, Procedural));

        var proposal = Assert.Single(await _strategy.ExamineAsync(10, CancellationToken.None));

        Assert.Equal("Book 1: Work 1", proposal.SubjectLabel);
    }

    [Fact]
    public async Task Examine_oneCardPerFinding_andNoneForABookWithout()
    {
        StubRows(
            Row(1, Procedural, Cozy), Row(2, Procedural, Cozy), Row(3, Procedural, Cozy));

        var proposals = await _strategy.ExamineAsync(10, CancellationToken.None);

        Assert.Equal(["book:10:work:1:genre:2", "book:10:work:1:genre:3"], proposals.Select(p => p.SubjectKey));
        Assert.Empty(await _strategy.ExamineAsync(99, CancellationToken.None));
    }

    [Fact]
    public async Task TheFindingIsComputedOnce()
    {
        StubRows(Row(1, Procedural), Row(2, Procedural), Row(3, Procedural));

        await _strategy.GetBookIdsAsync(CancellationToken.None);
        await _strategy.ExamineAsync(10, CancellationToken.None);
        await _strategy.ExamineAsync(20, CancellationToken.None);

        await _dispatcher.Received(1).Query(Arg.Any<GetAuthorWorkGenres>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BooksWhoseRemovalsAreAllOnRecord_takeNoPlaceInTheBookLimit()
    {
        // More books than a run's default limit of 50, all decided or waiting,
        // and one fresh book after them: only the fresh one is to examine.
        const int decided = 60;
        var rows = Enumerable.Range(1, decided + 1)
            .Select(i => new AuthorWorkRow(i * 10, $"Book {i}", 1, i, $"Work {i}", 7, "Imogen Vale", [Procedural]))
            .ToArray();
        StubRows(rows);
        StubRecorded(Enumerable.Range(1, decided).Select(i => AuthorGenreSpreadSubject.Key(i * 10, i, Procedural)).ToArray());

        Assert.Equal([(decided + 1) * 10], await _strategy.GetBookIdsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ARemovalOnRecord_isLeftOut_andTheBookKeepsItsOthers()
    {
        StubRows(Row(1, Procedural, Cozy), Row(2, Procedural, Cozy), Row(3, Procedural, Cozy));
        StubRecorded(AuthorGenreSpreadSubject.Key(10, 1, Procedural));

        var proposal = Assert.Single(await _strategy.ExamineAsync(10, CancellationToken.None));
        Assert.Equal(AuthorGenreSpreadSubject.Key(10, 1, Cozy), proposal.SubjectKey);
        Assert.Equal([10, 20, 30], await _strategy.GetBookIdsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ABookWithAWaitingBookGenresProposal_isLeftOut()
    {
        StubRows(Row(1, Procedural), Row(2, Procedural), Row(3, Procedural));
        StubWaiting(TidyProposalKind.BookGenres, 10);

        Assert.Equal([20, 30], await _strategy.GetBookIdsAsync(CancellationToken.None));
        Assert.Empty(await _strategy.ExamineAsync(10, CancellationToken.None));
        Assert.Single(await _strategy.ExamineAsync(20, CancellationToken.None));
    }

    [Fact]
    public async Task BookGenres_proposesNothingForABookWithAWaitingAuthorGenreSpreadProposal()
    {
        StubWaiting(TidyProposalKind.AuthorGenreSpread, 12);
        _dispatcher.Query(Arg.Any<GetBookGenres>(), Arg.Any<CancellationToken>())
            .Returns(new BookGenreDetail(12, "Dune", false, null, "Frank Herbert", null, null, null, null, [new WorkGenres(100, [])]));
        var ai = Substitute.For<IAIAssistantService>();
        var bookGenres = new BookGenresTidyStrategy(_dispatcher, ai);

        Assert.Empty(await bookGenres.ExamineAsync(12, CancellationToken.None));
        await ai.DidNotReceive().SuggestBookGenresAsync(Arg.Any<BookGenresSuggestBook>(), Arg.Any<CancellationToken>());
    }
}
