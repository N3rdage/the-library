using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using NSubstitute;

namespace BookTracker.Tests.Application.Tidy.Synopsis;

// Unit tests for the WorkSynopsisLookup applier with the dispatcher faked.
[Trait("Category", TestCategories.Unit)]
public class WorkSynopsisLookupApplierTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly WorkSynopsisLookupApplier _applier;

    public WorkSynopsisLookupApplierTests() => _applier = new WorkSynopsisLookupApplier(_dispatcher);

    private Task ApplyAsync(string subject, string payload) =>
        _applier.ApplyAsync(new TidyProposalToApply(1, TidyProposalKind.WorkSynopsisLookup, subject, payload), CancellationToken.None);

    private static string Payload(int workId) =>
        SynopsisLookupPayload.Serialize(new SynopsisLookupPayload(workId, "A story.", SynopsisSource.OpenLibrary));

    [Fact]
    public void Kind_isWorkSynopsisLookup() => Assert.Equal(TidyProposalKind.WorkSynopsisLookup, _applier.Kind);

    [Fact]
    public async Task Apply_dispatchesTheFillCommand()
    {
        await ApplyAsync("work:5", Payload(5));

        await _dispatcher.Received(1).Send(
            new FillWorkSynopsisFromCatalogue(5, "A story.", SynopsisSource.OpenLibrary), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Apply_badSubjectPayloadOrMismatch_isADomainRuleError()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("book:5", Payload(5)));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("work:5", "nonsense"));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("work:5", Payload(6)));
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default!, default);
    }
}
