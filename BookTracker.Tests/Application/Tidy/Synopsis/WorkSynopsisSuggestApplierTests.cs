using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using NSubstitute;

namespace BookTracker.Tests.Application.Tidy.Synopsis;

// Unit tests for the WorkSynopsisSuggest applier and its payload, with the
// dispatcher faked.
[Trait("Category", TestCategories.Unit)]
public class WorkSynopsisSuggestApplierTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly WorkSynopsisSuggestApplier _applier;

    public WorkSynopsisSuggestApplierTests() => _applier = new WorkSynopsisSuggestApplier(_dispatcher);

    private Task ApplyAsync(string subject, string payload) =>
        _applier.ApplyAsync(new TidyProposalToApply(1, TidyProposalKind.WorkSynopsisSuggest, subject, payload), CancellationToken.None);

    private static string Payload(int workId) =>
        SynopsisSuggestPayload.Serialize(new SynopsisSuggestPayload(workId, "Death takes an apprentice."));

    [Fact]
    public void Kind_isWorkSynopsisSuggest() => Assert.Equal(TidyProposalKind.WorkSynopsisSuggest, _applier.Kind);

    [Fact]
    public async Task Apply_dispatchesTheSuggestCommand()
    {
        await ApplyAsync("work:5", Payload(5));

        await _dispatcher.Received(1).Send(
            new SuggestWorkSynopsis(5, "Death takes an apprentice."), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Apply_badSubjectPayloadOrMismatch_isADomainRuleError()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("book:5", Payload(5)));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("work:5", "nonsense"));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("work:5", Payload(6)));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("work:5", """{"workId":5,"text":" ","basis":"modelKnowledge"}"""));
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default!, default);
    }

    [Fact]
    public async Task Apply_workGainedASynopsis_theCommandsRefusalIsPassedOn()
    {
        _dispatcher.Send(Arg.Any<SuggestWorkSynopsis>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new DomainRuleException(SuggestWorkSynopsisHandler.Gained)));

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("work:5", Payload(5)));

        Assert.Equal(SuggestWorkSynopsisHandler.Gained, ex.Message);
    }

    [Fact]
    public void Payload_isWrittenInAFixedShapeAndTrimmed() =>
        Assert.Equal("""{"workId":3,"text":"New.","basis":"modelKnowledge"}""",
            SynopsisSuggestPayload.Serialize(new SynopsisSuggestPayload(3, " New.\n")));

    [Fact]
    public void Payload_roundTrips()
    {
        var payload = new SynopsisSuggestPayload(3, "A \"quoted\" synopsis.");

        Assert.Equal(payload, SynopsisSuggestPayload.Parse(SynopsisSuggestPayload.Serialize(payload)));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("""{"workId":3,"text":"","basis":"modelKnowledge"}""")]
    [InlineData("""{"workId":3,"basis":"modelKnowledge"}""")]
    [InlineData("""{"workId":3,"text":"New.","basis":"catalogue"}""")]
    public void Payload_unreadable_isNull(string json) => Assert.Null(SynopsisSuggestPayload.Parse(json));
}
