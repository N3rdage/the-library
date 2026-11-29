using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data.Models;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy.Synopsis;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace BookTracker.Tests.Services.Tidy.Synopsis;

// Unit tests for the WorkSynopsisTidy strategy with the dispatcher and the AI
// faked. AiUsage is recorded by the providers (TidySynopsisProviderTests), and
// the run's limits are kept by the runner, one call per examine.
[Trait("Category", TestCategories.Unit)]
public class WorkSynopsisTidyStrategyTests
{
    private const string Messy = "\"A triumph!\" — The Times. Death takes an apprentice.";
    private const string Clean = "Death takes an apprentice.";

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IAIAssistantService _ai = Substitute.For<IAIAssistantService>();
    private readonly WorkSynopsisTidyStrategy _strategy;

    public WorkSynopsisTidyStrategyTests() =>
        _strategy = new WorkSynopsisTidyStrategy(_dispatcher, _ai, NullLogger<WorkSynopsisTidyStrategy>.Instance);

    private void StubBook(params BookSynopsisTidyWork[] works) =>
        _dispatcher.Query(Arg.Is<GetBookSynopsisTidy>(q => q.BookId == 7), Arg.Any<CancellationToken>())
            .Returns(new BookSynopsisTidy(7, "Mort", works));

    private static BookSynopsisTidyWork Work(int id, string synopsis, SynopsisSource source = SynopsisSource.OpenLibrary, string title = "Mort") =>
        new(id, title, "Terry Pratchett", synopsis, source);

    private void StubAi(SynopsisTidyResult? result) =>
        _ai.TidySynopsisAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(result);

    private Task<IReadOnlyList<NewTidyProposal>> ExamineAsync() =>
        _strategy.ExamineAsync(7, CancellationToken.None);

    [Fact]
    public void Kind_isWorkSynopsisTidy() => Assert.Equal(TidyProposalKind.WorkSynopsisTidy, _strategy.Kind);

    [Fact]
    public async Task GetBookIds_areTheFirstBooksOfMessyWorks_byIdOnce()
    {
        _dispatcher.Query(Arg.Any<GetSynopsisTidyCandidates>(), Arg.Any<CancellationToken>()).Returns(new[]
        {
            new SynopsisTidyCandidate(1, 9, Messy),
            new SynopsisTidyCandidate(2, 4, Clean),
            new SynopsisTidyCandidate(3, 3, "<p>Text.</p>"),
            new SynopsisTidyCandidate(4, 9, "Cut off..."),
        });

        Assert.Equal([3, 9], await _strategy.GetBookIdsAsync(CancellationToken.None));
        await _ai.DidNotReceiveWithAnyArgs().TidySynopsisAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Examine_messyWork_proposesTheTidiedTextWithTheBefore()
    {
        StubBook(Work(20, Messy, SynopsisSource.GoogleBooks));
        StubAi(new SynopsisTidyResult(false, $"  {Clean} ", "Removed a review quote."));

        var proposal = Assert.Single(await ExamineAsync());

        Assert.Equal(TidyProposalKind.WorkSynopsisTidy, proposal.Kind);
        Assert.Equal("work:20", proposal.SubjectKey);
        Assert.Equal("Mort", proposal.SubjectLabel);
        Assert.Equal(Messy, proposal.CurrentValue);
        Assert.Equal(Clean, proposal.ProposedValue);
        Assert.Equal(new SynopsisTidyPayload(20, Messy, Clean), SynopsisTidyPayload.Parse(proposal.Payload));
        Assert.Equal("The Google Books text has a review quote. Removed a review quote.", proposal.Reason);
        Assert.Equal(WorkSynopsisTidyStrategy.Confidence, proposal.Confidence);
        await _ai.Received(1).TidySynopsisAsync("Mort", "Terry Pratchett", Messy, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_markupIsCleanedBeforeTheModelSeesIt()
    {
        StubBook(Work(20, "<p>Death &amp; his apprentice.</p>"));
        StubAi(new SynopsisTidyResult(true, null, "Fine."));

        await ExamineAsync();

        await _ai.Received(1).TidySynopsisAsync("Mort", "Terry Pratchett", "Death & his apprentice.", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_modelSaysFine_isNone()
    {
        StubBook(Work(20, Messy));
        StubAi(new SynopsisTidyResult(true, null, "Already clean."));

        Assert.Empty(await ExamineAsync());
    }

    [Fact]
    public async Task Examine_malformedAnswer_isNone()
    {
        StubBook(Work(20, Messy));
        StubAi(null);

        Assert.Empty(await ExamineAsync());
    }

    [Fact]
    public async Task Examine_sameTextBack_isNone()
    {
        StubBook(Work(20, Messy));
        StubAi(new SynopsisTidyResult(false, Messy, "Nothing to remove."));

        Assert.Empty(await ExamineAsync());
    }

    [Fact]
    public async Task Examine_answerOverTheLimit_isNone()
    {
        StubBook(Work(20, Messy));
        StubAi(new SynopsisTidyResult(false, new string('x', SynopsisRules.MaxLength + 1), "Long."));

        Assert.Empty(await ExamineAsync());
    }

    [Theory]
    [InlineData(SynopsisSource.Manual)]
    [InlineData(SynopsisSource.Ai)]
    public async Task Examine_handTypedOrAiText_isNeverSent(SynopsisSource source)
    {
        StubBook(Work(20, Messy, source));

        Assert.Empty(await ExamineAsync());
        await _ai.DidNotReceiveWithAnyArgs().TidySynopsisAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Examine_cleanText_makesNoCall()
    {
        StubBook(Work(20, Clean));

        Assert.Empty(await ExamineAsync());
        await _ai.DidNotReceiveWithAnyArgs().TidySynopsisAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Examine_goneBook_isNone()
    {
        Assert.Empty(await ExamineAsync());
        await _ai.DidNotReceiveWithAnyArgs().TidySynopsisAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Examine_severalMessyWorks_makesOneCallForTheFirst()
    {
        StubBook(Work(20, Clean, title: "Mort"), Work(21, Messy, title: "Eric"), Work(22, "Cut off and", title: "Sourcery"));
        StubAi(new SynopsisTidyResult(false, Clean, "Removed a review quote."));

        var proposal = Assert.Single(await ExamineAsync());

        Assert.Equal("work:21", proposal.SubjectKey);
        Assert.Equal("Mort: Eric", proposal.SubjectLabel);
        await _ai.Received(1).TidySynopsisAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
