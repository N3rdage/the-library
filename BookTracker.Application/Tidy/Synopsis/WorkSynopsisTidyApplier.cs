using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>Carries out an accepted <c>WorkSynopsisTidy</c> proposal: replaces
/// the work's catalogue synopsis with the payload's tidied text, recorded as
/// Ai, with <see cref="TidyWorkSynopsis"/>. An unreadable subject or payload,
/// or a subject and payload naming different works, throws
/// <see cref="DomainRuleException"/>; so does a work whose synopsis is no
/// longer the payload's before text, or is no longer catalogue text, which is
/// left alone. A gone work throws <see cref="NotFoundException"/>. The accept
/// handler reports either as a failed decision with the proposal still
/// waiting.</summary>
public sealed class WorkSynopsisTidyApplier(IDispatcher dispatcher) : ITidyProposalApplier
{
    public TidyProposalKind Kind => TidyProposalKind.WorkSynopsisTidy;

    public Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct)
    {
        if (!SynopsisLookupSubject.TryParseWorkId(proposal.SubjectKey, out var workId))
            throw new DomainRuleException("This proposal does not name a work.");

        var payload = SynopsisTidyPayload.Parse(proposal.Payload)
            ?? throw new DomainRuleException("This proposal's synopsis could not be read.");
        if (payload.WorkId != workId)
            throw new DomainRuleException("This proposal's synopsis is for a different work.");

        return dispatcher.Send(new TidyWorkSynopsis(workId, payload.Before, payload.Text), ct);
    }
}
