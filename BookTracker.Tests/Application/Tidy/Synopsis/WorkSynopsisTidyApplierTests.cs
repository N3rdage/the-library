using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using NSubstitute;

namespace BookTracker.Tests.Application.Tidy.Synopsis;

// Unit tests for the WorkSynopsisTidy applier and its payload, with the
// dispatcher faked.
[Trait("Category", TestCategories.Unit)]
public class WorkSynopsisTidyApplierTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly WorkSynopsisTidyApplier _applier;

    public WorkSynopsisTidyApplierTests() => _applier = new WorkSynopsisTidyApplier(_dispatcher);

    private Task ApplyAsync(string subject, string payload) =>
        _applier.ApplyAsync(new TidyProposalToApply(1, TidyProposalKind.WorkSynopsisTidy, subject, payload), CancellationToken.None);

    private static string Payload(int workId) =>
        SynopsisTidyPayload.Serialize(new SynopsisTidyPayload(workId, "\"A triumph!\" A story.", "A story."));

    [Fact]
    public void Kind_isWorkSynopsisTidy() => Assert.Equal(TidyProposalKind.WorkSynopsisTidy, _applier.Kind);

    [Fact]
    public async Task Apply_dispatchesTheTidyCommandWithTheBeforeText()
    {
        await ApplyAsync("work:5", Payload(5));

        await _dispatcher.Received(1).Send(
            new TidyWorkSynopsis(5, "\"A triumph!\" A story.", "A story."), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Apply_badSubjectPayloadOrMismatch_isADomainRuleError()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("book:5", Payload(5)));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("work:5", "nonsense"));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("work:5", Payload(6)));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("work:5", """{"workId":5,"before":"x","text":" "}"""));
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default!, default);
    }

    [Fact]
    public void Payload_isWrittenInAFixedShapeAndTrimmed() =>
        Assert.Equal("""{"workId":3,"before":"Old.","text":"New."}""",
            SynopsisTidyPayload.Serialize(new SynopsisTidyPayload(3, " Old. ", "New.\n")));

    [Fact]
    public void Payload_roundTrips()
    {
        var payload = new SynopsisTidyPayload(3, "Old \"quoted\".", "New.");

        Assert.Equal(payload, SynopsisTidyPayload.Parse(SynopsisTidyPayload.Serialize(payload)));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("""{"workId":3,"before":"","text":"New."}""")]
    [InlineData("""{"workId":3,"text":"New."}""")]
    public void Payload_unreadable_isNull(string json) => Assert.Null(SynopsisTidyPayload.Parse(json));
}
