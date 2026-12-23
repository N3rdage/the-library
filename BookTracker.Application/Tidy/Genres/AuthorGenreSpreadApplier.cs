using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>Carries out an accepted <c>AuthorGenreSpread</c> proposal: removes
/// the genre from the one work with <see cref="SetBookWorkGenres"/>. Throws
/// <see cref="DomainRuleException"/> when the work is no longer in the book.
/// Applying twice, or when the work no longer carries the genre, changes
/// nothing.</summary>
public sealed class AuthorGenreSpreadApplier(IDispatcher dispatcher) : ITidyProposalApplier
{
    public TidyProposalKind Kind => TidyProposalKind.AuthorGenreSpread;

    public async Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct)
    {
        var payload = AuthorGenreSpreadPayload.Parse(proposal.Payload)
            ?? throw new DomainRuleException("This proposal's genre could not be read.");

        var book = await dispatcher.Query(new GetBookGenres(payload.BookId), ct)
            ?? throw new NotFoundException($"Book {payload.BookId} not found.");
        var work = book.Works.FirstOrDefault(w => w.WorkId == payload.WorkId)
            ?? throw new DomainRuleException($"Work {payload.WorkId} is no longer in this book.");
        if (!work.GenreIds.Contains(payload.GenreId)) return;

        var remaining = work.GenreIds.Where(id => id != payload.GenreId).ToList();
        await dispatcher.Send(
            new SetBookWorkGenres(payload.BookId, [new BookGenresWorkPayload(payload.WorkId, remaining)]), ct);
    }
}
