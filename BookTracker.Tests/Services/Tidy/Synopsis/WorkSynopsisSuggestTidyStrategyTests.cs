using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data.Models;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy.Synopsis;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace BookTracker.Tests.Services.Tidy.Synopsis;

// Unit tests for the WorkSynopsisSuggest strategy with the dispatcher and the
// AI faked. AiUsage is recorded by the providers (SuggestSynopsisProviderTests),
// and the run's limits are kept by the runner, one call per examine.
[Trait("Category", TestCategories.Unit)]
public class WorkSynopsisSuggestTidyStrategyTests
{
    private const string Text = "Death takes an apprentice.";

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IAIAssistantService _ai = Substitute.For<IAIAssistantService>();
    private readonly WorkSynopsisSuggestTidyStrategy _strategy;

    public WorkSynopsisSuggestTidyStrategyTests() =>
        _strategy = new WorkSynopsisSuggestTidyStrategy(_dispatcher, _ai, NullLogger<WorkSynopsisSuggestTidyStrategy>.Instance);

    private void StubBook(params SynopsisSuggestWork[] works) =>
        _dispatcher.Query(Arg.Is<GetBookSynopsisSuggest>(q => q.BookId == 7), Arg.Any<CancellationToken>())
            .Returns(new BookSynopsisSuggest(7, "Mort", works));

    private static SynopsisSuggestWork Work(int id, string title = "Mort") =>
        new(id, title, null, ["Terry Pratchett"], 1987, "Discworld", "4", ["Fantasy"]);

    private void StubAi(SynopsisSuggestResult? result) =>
        _ai.SuggestSynopsisAsync(Arg.Any<SynopsisSuggestWork>(), Arg.Any<CancellationToken>()).Returns(result);

    private Task<IReadOnlyList<NewTidyProposal>> ExamineAsync() =>
        _strategy.ExamineAsync(7, CancellationToken.None);

    [Fact]
    public void Kind_isWorkSynopsisSuggest() => Assert.Equal(TidyProposalKind.WorkSynopsisSuggest, _strategy.Kind);

    [Fact]
    public async Task GetBookIds_areTheFirstBooksOfCandidates_byIdOnce()
    {
        _dispatcher.Query(Arg.Any<GetSynopsisSuggestCandidates>(), Arg.Any<CancellationToken>()).Returns(new[]
        {
            new SynopsisSuggestCandidate(1, 9),
            new SynopsisSuggestCandidate(2, 4),
            new SynopsisSuggestCandidate(3, 9),
        });

        Assert.Equal([4, 9], await _strategy.GetBookIdsAsync(CancellationToken.None));
        await _ai.DidNotReceiveWithAnyArgs().SuggestSynopsisAsync(default!, default);
    }

    [Fact]
    public async Task Examine_knownWork_proposesTheTextWithItsBasis()
    {
        var work = Work(20);
        StubBook(work);
        StubAi(new SynopsisSuggestResult(true, $"  {Text} "));

        var proposal = Assert.Single(await ExamineAsync());

        Assert.Equal(TidyProposalKind.WorkSynopsisSuggest, proposal.Kind);
        Assert.Equal("work:20", proposal.SubjectKey);
        Assert.Equal("Mort", proposal.SubjectLabel);
        Assert.Equal("", proposal.CurrentValue);
        Assert.Equal(Text, proposal.ProposedValue);
        var payload = SynopsisSuggestPayload.Parse(proposal.Payload);
        Assert.Equal(new SynopsisSuggestPayload(20, Text), payload);
        Assert.Equal(SynopsisSuggestPayload.ModelKnowledge, payload!.Basis);
        Assert.Equal(SynopsisSuggestPayload.ModelKnowledgeNote, proposal.Reason);
        Assert.Equal(WorkSynopsisSuggestTidyStrategy.Confidence, proposal.Confidence);
        await _ai.Received(1).SuggestSynopsisAsync(work, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_modelDoesNotKnowTheWork_isNone()
    {
        StubBook(Work(20));
        StubAi(new SynopsisSuggestResult(false, null));

        Assert.Empty(await ExamineAsync());
    }

    [Fact]
    public async Task Examine_unusableAnswer_isNone()
    {
        StubBook(Work(20));
        StubAi(null);

        Assert.Empty(await ExamineAsync());
    }

    [Fact]
    public async Task Examine_answerOverTheLimit_isNone()
    {
        StubBook(Work(20));
        StubAi(new SynopsisSuggestResult(true, new string('x', SynopsisRules.MaxLength + 1)));

        Assert.Empty(await ExamineAsync());
    }

    [Fact]
    public async Task Examine_noCandidateWork_makesNoCall()
    {
        StubBook();

        Assert.Empty(await ExamineAsync());
        await _ai.DidNotReceiveWithAnyArgs().SuggestSynopsisAsync(default!, default);
    }

    [Fact]
    public async Task Examine_goneBook_isNone()
    {
        Assert.Empty(await ExamineAsync());
        await _ai.DidNotReceiveWithAnyArgs().SuggestSynopsisAsync(default!, default);
    }

    [Fact]
    public async Task Examine_severalWorks_makesOneCallForTheFirst()
    {
        StubBook(Work(21, "Eric"), Work(22, "Sourcery"));
        StubAi(new SynopsisSuggestResult(true, Text));

        var proposal = Assert.Single(await ExamineAsync());

        Assert.Equal("work:21", proposal.SubjectKey);
        Assert.Equal("Mort: Eric", proposal.SubjectLabel);
        await _ai.Received(1).SuggestSynopsisAsync(Arg.Any<SynopsisSuggestWork>(), Arg.Any<CancellationToken>());
    }
}
