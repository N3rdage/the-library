using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>Carries out an accepted <c>BookGenres</c> proposal: sets each work
/// in the payload to its proposed genres with <see cref="SetBookWorkGenres"/>,
/// one save that also bumps the book's <c>UpdatedAt</c>. Applying twice leaves
/// the same genres.</summary>
public sealed class BookGenresApplier(IDispatcher dispatcher) : ITidyProposalApplier
{
    public TidyProposalKind Kind => TidyProposalKind.BookGenres;

    public async Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct)
    {
        const string prefix = "book:";
        if (!proposal.SubjectKey.StartsWith(prefix, StringComparison.Ordinal)
            || !int.TryParse(proposal.SubjectKey.AsSpan(prefix.Length), out var bookId))
            throw new DomainRuleException("This proposal does not name a book.");

        var payload = BookGenresPayload.Parse(proposal.Payload)
            ?? throw new DomainRuleException("This proposal's genres could not be read.");

        await dispatcher.Send(new SetBookWorkGenres(bookId, payload.Works), ct);
    }
}
