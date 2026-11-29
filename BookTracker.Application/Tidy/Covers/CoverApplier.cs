using BookTracker.Application.Books;
using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Covers;

/// <summary>Carries out an accepted <c>Cover</c> proposal: gives the edition
/// the payload's cover URL, not as the user's own, and the book too when its
/// default cover is empty or was the edition's old one. A payload without a
/// URL is "needs a photo": accepting records that and changes nothing. An
/// edition already on the URL is a no-op, so applying twice is harmless; one
/// that has since become the user's own photo is refused. The cover mirror
/// swaps the upstream URL for a stored copy afterwards on its own.</summary>
public sealed class CoverApplier(IDispatcher dispatcher) : ITidyProposalApplier
{
    public TidyProposalKind Kind => TidyProposalKind.Cover;

    public async Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct)
    {
        if (!CoverSubject.TryParseEditionId(proposal.SubjectKey, out var editionId))
            throw new DomainRuleException("This proposal does not name an edition.");

        var payload = CoverPayload.Parse(proposal.Payload)
            ?? throw new DomainRuleException("This proposal's cover could not be read.");
        if (payload.EditionId != editionId)
            throw new DomainRuleException("This proposal's cover is for a different edition.");

        var state = await dispatcher.Query(new GetEditionCoverState(editionId), ct)
            ?? throw new NotFoundException($"Edition {editionId} not found.");

        if (state.IsUserSupplied)
            throw new DomainRuleException("This edition now has a cover of your own, so the proposal was not applied.");

        if (string.IsNullOrWhiteSpace(payload.Url) || state.CoverUrl == payload.Url) return;

        await dispatcher.Send(new SetEditionCover(editionId, payload.Url, IsUserSupplied: false), ct);

        if (string.IsNullOrWhiteSpace(state.BookDefaultCoverArtUrl) || state.BookDefaultCoverArtUrl == state.CoverUrl)
            await dispatcher.Send(new SetBookCover(state.BookId, payload.Url), ct);
    }
}
