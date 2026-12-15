using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Works;
using BookTracker.Application.Works;
using BookTracker.Data.Models;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy.Works;
using NSubstitute;

namespace BookTracker.Tests.Services.Tidy.Works;

// Unit tests for the MissingWorks strategy with the dispatcher and the AI faked.
[Trait("Category", TestCategories.Unit)]
public class MissingWorksTidyStrategyTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IAIAssistantService _ai = Substitute.For<IAIAssistantService>();
    private readonly MissingWorksTidyStrategy _strategy;

    public MissingWorksTidyStrategyTests()
    {
        _dispatcher.Query(Arg.Is<GetBookContents>(q => q.BookId == 7), Arg.Any<CancellationToken>())
            .Returns(new BookContents(7, "Skeleton Crew", "Stories", "Stephen King",
                [new BookContentsWork(1, "The Mist", ["Stephen King"]), new BookContentsWork(2, "Gramma", ["Stephen King"])], [3]));
        _strategy = new MissingWorksTidyStrategy(_dispatcher, _ai);
    }

    private void StubAi(string reasoning, params ContentsEntry[] entries) =>
        _ai.SuggestContentsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new ContentsSuggestionResult(entries, reasoning));

    [Fact]
    public void Kind_isMissingWorks() => Assert.Equal(TidyProposalKind.MissingWorks, _strategy.Kind);

    [Fact]
    public async Task GetBookIds_isTheCandidatesQuery()
    {
        _dispatcher.Query(Arg.Any<GetMissingWorksCandidates>(), Arg.Any<CancellationToken>()).Returns(new[] { 3, 9 });

        Assert.Equal([3, 9], await _strategy.GetBookIdsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Examine_skipsWorksOnTheBook_andRepeats_withOneAiCall()
    {
        StubAi("Overall.",
            new ContentsEntry("The Mist", "Stephen King", 1980, 90, null),
            new ContentsEntry("Nona", "Stephen King", 1978, 60, null),
            new ContentsEntry("the nona!", null, null, 30, null),
            new ContentsEntry("Gramma", null, null, 80, null));

        var proposals = await _strategy.ExamineAsync(7, CancellationToken.None);

        var proposal = Assert.Single(proposals);
        Assert.Equal(MissingWorksSubject.Key(7, "Nona"), proposal.SubjectKey);
        await _ai.Received(1).SuggestContentsAsync("Skeleton Crew", "Stephen King", "Stories",
            Arg.Is<IReadOnlyList<string>>(w => w.SequenceEqual(new[] { "The Mist", "Gramma" })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_carriesConfidence_andShowsWhatWillBeAdded()
    {
        StubAi("Overall.",
            new ContentsEntry("Nona", "Stephen King", 1978, 12, "Short story."),
            new ContentsEntry("Cycle", null, null, 5, null));

        var proposals = await _strategy.ExamineAsync(7, CancellationToken.None);

        Assert.Equal([12, 5], proposals.Select(p => p.Confidence));
        var first = proposals[0];
        Assert.Equal((TidyProposalKind.MissingWorks, "Skeleton Crew", "The Mist; Gramma"), (first.Kind, first.SubjectLabel, first.CurrentValue));
        Assert.Equal("Add \"Nona\" by Stephen King (1978)", first.ProposedValue);
        Assert.Equal("Entry 1 of 2 in the proposed contents. Short story.", first.Reason);
        Assert.Equal("""{"title":"Nona","authors":["Stephen King"],"year":1978}""", first.Payload);

        var second = proposals[1];
        Assert.Equal("Add \"Cycle\" by Stephen King", second.ProposedValue);
        Assert.Equal("Entry 2 of 2 in the proposed contents. Overall.", second.Reason);
        Assert.Equal("""{"title":"Cycle","authors":["Stephen King"],"year":null}""", second.Payload);
    }

    private void StubBook(params BookContentsWork[] works) =>
        _dispatcher.Query(Arg.Is<GetBookContents>(q => q.BookId == 8), Arg.Any<CancellationToken>())
            .Returns(new BookContents(8, "Doctor Death", null, "Gene Wolfe", works, []));

    [Fact]
    public async Task Examine_aMisspeltWork_isCorrectedNotAdded()
    {
        StubBook(new BookContentsWork(4, "Teh Island of Doctor Death and Other Stories", ["Gene Wolfe"]));
        StubAi("Overall.", new ContentsEntry("The Island of Doctor Death and Other Stories", "Gene Wolfe", 1970, 70, "A novella."));

        var proposal = Assert.Single(await _strategy.ExamineAsync(8, CancellationToken.None));

        Assert.Equal("Correct the title: \"Teh Island of Doctor Death and Other Stories\" to \"The Island of Doctor Death and Other Stories\"", proposal.ProposedValue);
        Assert.StartsWith("Entry 1 of 1 in the proposed contents. The book has \"Teh Island of Doctor Death and Other Stories\", which looks like the same work misspelt. A novella.", proposal.Reason);
        var payload = MissingWorkPayload.Parse(proposal.Payload)!;
        Assert.Equal((4, "Teh Island of Doctor Death and Other Stories"), (payload.CorrectsWorkId, payload.CorrectsTitle));
        Assert.Equal(MissingWorksSubject.Key(8, "The Island of Doctor Death and Other Stories"), proposal.SubjectKey);
    }

    [Fact]
    public async Task Examine_aWorkClaimedExactly_isNotACorrectionTarget()
    {
        StubBook(new BookContentsWork(4, "The Island of Doctor Deth", ["Gene Wolfe"]));
        StubAi("Overall.",
            new ContentsEntry("The Island of Doctor Deth", "Gene Wolfe", null, 50, null),
            new ContentsEntry("The Island of Doctor Death", "Gene Wolfe", null, 50, null));

        var proposal = Assert.Single(await _strategy.ExamineAsync(8, CancellationToken.None));

        Assert.StartsWith("Add ", proposal.ProposedValue);
        Assert.Null(MissingWorkPayload.Parse(proposal.Payload)!.CorrectsWorkId);
    }

    [Fact]
    public async Task Examine_oneWork_isCorrectedByOnlyTheFirstEntry()
    {
        StubBook(new BookContentsWork(4, "The Island of Doctor Deth", ["Gene Wolfe"]));
        StubAi("Overall.",
            new ContentsEntry("The Island of Doctor Death", "Gene Wolfe", null, 50, null),
            new ContentsEntry("The Island of Doctor Deathe", "Gene Wolfe", null, 50, null));

        var proposals = await _strategy.ExamineAsync(8, CancellationToken.None);

        Assert.Equal([(int?)4, null], proposals.Select(p => MissingWorkPayload.Parse(p.Payload)!.CorrectsWorkId));
    }

    // The strategy's adds beside a claimed near title must be ones the applier
    // carries out, or an accept would be refused on every run.
    private async Task ApplyEachAsync(IEnumerable<NewTidyProposal> proposals)
    {
        _dispatcher.Query(Arg.Any<FindLibraryWork>(), Arg.Any<CancellationToken>()).Returns((int?)null);
        _dispatcher.Send(Arg.Any<CreateWorkOnBook>(), Arg.Any<CancellationToken>()).Returns((int?)99);
        var applier = new MissingWorkApplier(_dispatcher);
        foreach (var p in proposals)
            await applier.ApplyAsync(new TidyProposalToApply(1, p.Kind, p.SubjectKey, p.Payload), CancellationToken.None);
    }

    [Fact]
    public async Task Examine_anAddBesideAWorkClaimedExactly_isAcceptedByTheApplier()
    {
        StubBook(new BookContentsWork(4, "The Island of Doctor Deth", ["Gene Wolfe"]));
        StubAi("Overall.",
            new ContentsEntry("The Island of Doctor Deth", "Gene Wolfe", null, 50, null),
            new ContentsEntry("The Island of Doctor Death", "Gene Wolfe", null, 50, null));

        var proposals = await _strategy.ExamineAsync(8, CancellationToken.None);

        Assert.True(MissingWorkPayload.Parse(Assert.Single(proposals).Payload)!.DistinctFromNear);
        await ApplyEachAsync(proposals);
        await _dispatcher.Received(1).Send(
            Arg.Is<CreateWorkOnBook>(c => c.Title == "The Island of Doctor Death"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_anAddBesideAWorkAnEarlierEntryCorrects_isAcceptedByTheApplier()
    {
        StubBook(new BookContentsWork(4, "The Island of Doctor Deth", ["Gene Wolfe"]));
        StubAi("Overall.",
            new ContentsEntry("The Island of Doctor Death", "Gene Wolfe", null, 50, null),
            new ContentsEntry("The Island of Doctor Deathe", "Gene Wolfe", null, 50, null));

        var proposals = await _strategy.ExamineAsync(8, CancellationToken.None);

        await ApplyEachAsync(proposals.Skip(1));
        await _dispatcher.Received(1).Send(
            Arg.Is<CreateWorkOnBook>(c => c.Title == "The Island of Doctor Deathe"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_aPlainAdd_carriesNoDistinctFlag()
    {
        StubBook(new BookContentsWork(4, "The Fifth Head of Cerberus", ["Gene Wolfe"]));
        StubAi("Overall.", new ContentsEntry("The Island of Doctor Death", "Gene Wolfe", null, 50, null));

        var proposal = Assert.Single(await _strategy.ExamineAsync(8, CancellationToken.None));

        Assert.DoesNotContain("distinctFromNear", proposal.Payload);
    }

    [Fact]
    public async Task Examine_aNearTitleByAnotherAuthor_isAnAdd()
    {
        StubBook(new BookContentsWork(4, "Teh Island of Doctor Death", ["Gene Wolfe"]));
        StubAi("Overall.", new ContentsEntry("The Island of Doctor Death", "Stephen King", null, 50, null));

        var proposal = Assert.Single(await _strategy.ExamineAsync(8, CancellationToken.None));

        Assert.StartsWith("Add ", proposal.ProposedValue);
        Assert.Null(MissingWorkPayload.Parse(proposal.Payload)!.CorrectsWorkId);
    }

    [Fact]
    public async Task Examine_emptyAnswer_proposesNothing()
    {
        StubAi("A single novel.");

        Assert.Empty(await _strategy.ExamineAsync(7, CancellationToken.None));
    }

    [Fact]
    public async Task Examine_bookGone_noAiCall()
    {
        Assert.Empty(await _strategy.ExamineAsync(99, CancellationToken.None));
        await _ai.DidNotReceiveWithAnyArgs().SuggestContentsAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task Examine_longReason_isCutToTheLimit()
    {
        StubAi(new string('x', 900), new ContentsEntry("Nona", null, null, 50, null));

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(TidyProposal.ReasonMaxLength, proposal.Reason.Length);
        Assert.EndsWith("…", proposal.Reason);
    }
}
