using BookTracker.Application.Genres;
using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>Carries out an accepted <c>GenreRename</c> proposal with
/// <see cref="RenameGenre"/>. Refused when the genre is gone or has been
/// renamed since the proposal was made; a genre already on the proposed name is
/// left alone, so a retry after a half-finished accept succeeds.</summary>
public sealed class GenreRenameApplier(IDispatcher dispatcher) : ITidyProposalApplier
{
    public TidyProposalKind Kind => TidyProposalKind.GenreRename;

    public async Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct)
    {
        if (GenreSubject.Parse(proposal.SubjectKey) is not { } genreId)
            throw new DomainRuleException("This proposal does not name a genre.");
        var payload = GenreRenamePayload.Parse(proposal.Payload);
        if (payload is null || payload.GenreId != genreId)
            throw new DomainRuleException("This proposal's genre could not be read.");

        var genres = await dispatcher.Query(new GetGenreList(), ct);
        var genre = genres.FirstOrDefault(g => g.Id == genreId);
        if (genre is not null && genre.Name == payload.ProposedName) return;
        if (genre is null || genre.Name != payload.CurrentName)
            throw new DomainRuleException("The genre has changed since this was proposed.");

        var result = await dispatcher.Send(new RenameGenre(genreId, payload.ProposedName), ct);
        if (!result.Success)
            throw new DomainRuleException(result.ErrorMessage ?? "The genre could not be renamed.");
    }
}
