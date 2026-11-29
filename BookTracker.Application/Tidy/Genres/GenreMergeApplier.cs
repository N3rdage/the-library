using BookTracker.Application.Genres;
using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>Carries out an accepted <c>GenreMerge</c> proposal with
/// <see cref="MergeGenre"/>. Refused when either genre is gone or has been
/// renamed since the proposal was made.</summary>
public sealed class GenreMergeApplier(IDispatcher dispatcher) : ITidyProposalApplier
{
    public TidyProposalKind Kind => TidyProposalKind.GenreMerge;

    public async Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct)
    {
        if (GenreSubject.Parse(proposal.SubjectKey) is not { } sourceId)
            throw new DomainRuleException("This proposal does not name a genre.");
        var payload = GenreMergePayload.Parse(proposal.Payload);
        if (payload is null || payload.SourceId != sourceId)
            throw new DomainRuleException("This proposal's genres could not be read.");

        var genres = await dispatcher.Query(new GetGenreList(), ct);
        var unchanged =
            genres.Any(g => g.Id == payload.SourceId && g.Name == payload.SourceName)
            && genres.Any(g => g.Id == payload.TargetId && g.Name == payload.TargetName);
        if (!unchanged)
            throw new DomainRuleException("The genres have changed since this was proposed.");

        var result = await dispatcher.Send(new MergeGenre(payload.SourceId, payload.TargetId), ct);
        if (!result.Success)
            throw new DomainRuleException(result.ErrorMessage ?? "The genres could not be merged.");
    }
}
