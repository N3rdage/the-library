using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>Carries out an accepted <c>WorkSynopsisLookup</c> proposal: gives
/// the work the payload's catalogue text and source with
/// <see cref="FillWorkSynopsisFromCatalogue"/>. An unreadable subject or
/// payload, or a subject and payload naming different works, throws
/// <see cref="DomainRuleException"/>; a work that has gained a synopsis since
/// is refused with a <see cref="DomainRuleException"/> and left alone; a gone
/// work throws <see cref="NotFoundException"/>.</summary>
public sealed class WorkSynopsisLookupApplier(IDispatcher dispatcher) : ITidyProposalApplier
{
    public TidyProposalKind Kind => TidyProposalKind.WorkSynopsisLookup;

    public Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct)
    {
        if (!SynopsisLookupSubject.TryParseWorkId(proposal.SubjectKey, out var workId))
            throw new DomainRuleException("This proposal does not name a work.");

        var payload = SynopsisLookupPayload.Parse(proposal.Payload)
            ?? throw new DomainRuleException("This proposal's synopsis could not be read.");
        if (payload.WorkId != workId)
            throw new DomainRuleException("This proposal's synopsis is for a different work.");

        return dispatcher.Send(new FillWorkSynopsisFromCatalogue(workId, payload.Text, payload.Source), ct);
    }
}
