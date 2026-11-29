using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data.Models;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy.Synopsis;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace BookTracker.Tests.Services.Tidy.Synopsis;

// Unit tests for the BookSynopsisSuggest strategy with the dispatcher and the
// AI faked. AiUsage is recorded by the providers
// (SuggestBookSynopsisProviderTests), and the run's limits are kept by the
// runner, one call per examine.
[Trait("Category", TestCategories.Unit)]
public class BookSynopsisSuggestTidyStrategyTests
{
    private const string Text = "The first three Discworld novels in one volume.";

    private static readonly BookSynopsisSuggestBook Omnibus = new(
        7, "The Death Trilogy", 2,
        [new BookSynopsisSuggestWork("Mort", ["Terry Pratchett"], 1987), new BookSynopsisSuggestWork("Reaper Man", ["Terry Pratchett"], 1991)],
        null, null, [], []);

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IAIAssistantService _ai = Substitute.For<IAIAssistantService>();
    private readonly BookSynopsisSuggestTidyStrategy _strategy;

    public BookSynopsisSuggestTidyStrategyTests() =>
        _strategy = new BookSynopsisSuggestTidyStrategy(_dispatcher, _ai, NullLogger<BookSynopsisSuggestTidyStrategy>.Instance);

    private void StubBook(BookSynopsisSuggestBook? book) =>
        _dispatcher.Query(Arg.Is<GetBookSynopsisSuggestFacts>(q => q.BookId == 7), Arg.Any<CancellationToken>())
            .Returns(book);

    private void StubAi(SynopsisSuggestResult? result) =>
        _ai.SuggestBookSynopsisAsync(Arg.Any<BookSynopsisSuggestBook>(), Arg.Any<CancellationToken>()).Returns(result);

    private Task<IReadOnlyList<NewTidyProposal>> ExamineAsync() =>
        _strategy.ExamineAsync(7, CancellationToken.None);

    [Fact]
    public void Kind_isBookSynopsisSuggest() => Assert.Equal(TidyProposalKind.BookSynopsisSuggest, _strategy.Kind);

    [Fact]
    public async Task GetBookIds_areTheCandidates()
    {
        _dispatcher.Query(Arg.Any<GetBookSynopsisSuggestCandidates>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<int>)[4, 9]);

        Assert.Equal([4, 9], await _strategy.GetBookIdsAsync(CancellationToken.None));
        await _ai.DidNotReceiveWithAnyArgs().SuggestBookSynopsisAsync(default!, default);
    }

    [Fact]
    public async Task Examine_knownBook_proposesTheTextWithItsBasis()
    {
        StubBook(Omnibus);
        StubAi(new SynopsisSuggestResult(true, $"  {Text} "));

        var proposal = Assert.Single(await ExamineAsync());

        Assert.Equal(TidyProposalKind.BookSynopsisSuggest, proposal.Kind);
        Assert.Equal("book:7", proposal.SubjectKey);
        Assert.Equal("The Death Trilogy", proposal.SubjectLabel);
        Assert.Equal("", proposal.CurrentValue);
        Assert.Equal(Text, proposal.ProposedValue);
        var payload = BookSynopsisSuggestPayload.Parse(proposal.Payload);
        Assert.Equal(new BookSynopsisSuggestPayload(7, Text), payload);
        Assert.Equal(SynopsisSuggestPayload.ModelKnowledge, payload!.Basis);
        Assert.Equal(SynopsisSuggestPayload.ModelKnowledgeNote, proposal.Reason);
        Assert.Equal(BookSynopsisSuggestTidyStrategy.Confidence, proposal.Confidence);
        await _ai.Received(1).SuggestBookSynopsisAsync(Omnibus, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_modelDoesNotKnowTheBook_isNone()
    {
        StubBook(Omnibus);
        StubAi(new SynopsisSuggestResult(false, null));

        Assert.Empty(await ExamineAsync());
    }

    [Fact]
    public async Task Examine_unusableAnswer_isNone()
    {
        StubBook(Omnibus);
        StubAi(null);

        Assert.Empty(await ExamineAsync());
    }

    [Fact]
    public async Task Examine_answerOverTheLimit_isNone()
    {
        StubBook(Omnibus);
        StubAi(new SynopsisSuggestResult(true, new string('x', SynopsisRules.MaxLength + 1)));

        Assert.Empty(await ExamineAsync());
    }

    [Fact]
    public async Task Examine_goneOrNoLongerACandidate_makesNoCall()
    {
        StubBook(null);

        Assert.Empty(await ExamineAsync());
        await _ai.DidNotReceiveWithAnyArgs().SuggestBookSynopsisAsync(default!, default);
    }
}
