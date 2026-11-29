using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>Carries out an accepted <c>WorkSynopsisSuggest</c> proposal: fills
/// the work's empty synopsis with the payload's text, recorded as Ai, with
/// <see cref="SuggestWorkSynopsis"/>. An unreadable subject or payload, or a
/// subject and payload naming different works, throws
/// <see cref="DomainRuleException"/>; so does a work that has gained a
/// synopsis since, which is left alone. A gone work throws
/// <see cref="NotFoundException"/>. The accept handler reports either as a
/// failed decision with the proposal still waiting.</summary>
public sealed class WorkSynopsisSuggestApplier(IDispatcher dispatcher) : ITidyProposalApplier
{
    public TidyProposalKind Kind => TidyProposalKind.WorkSynopsisSuggest;

    public Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct)
    {
        if (!SynopsisLookupSubject.TryParseWorkId(proposal.SubjectKey, out var workId))
            throw new DomainRuleException("This proposal does not name a work.");

        var payload = SynopsisSuggestPayload.Parse(proposal.Payload)
            ?? throw new DomainRuleException("This proposal's synopsis could not be read.");
        if (payload.WorkId != workId)
            throw new DomainRuleException("This proposal's synopsis is for a different work.");

        return dispatcher.Send(new SuggestWorkSynopsis(workId, payload.Text), ct);
    }
}
