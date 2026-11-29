using BookTracker.Application.Books;
using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>Carries out an accepted <c>BookSynopsisSuggest</c> proposal: fills
/// the book's empty synopsis with the payload's text, recorded as Ai, with
/// <see cref="SuggestBookSynopsis"/>. An unreadable subject or payload, or a
/// subject and payload naming different books, throws
/// <see cref="DomainRuleException"/>; so does a book that has gained a
/// synopsis since, which is left alone. A gone book throws
/// <see cref="NotFoundException"/>. The accept handler reports either as a
/// failed decision with the proposal still waiting.</summary>
public sealed class BookSynopsisSuggestApplier(IDispatcher dispatcher) : ITidyProposalApplier
{
    public TidyProposalKind Kind => TidyProposalKind.BookSynopsisSuggest;

    public Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct)
    {
        if (!BookSynopsisSubject.TryParseBookId(proposal.SubjectKey, out var bookId))
            throw new DomainRuleException("This proposal does not name a book.");

        var payload = BookSynopsisSuggestPayload.Parse(proposal.Payload)
            ?? throw new DomainRuleException("This proposal's synopsis could not be read.");
        if (payload.BookId != bookId)
            throw new DomainRuleException("This proposal's synopsis is for a different book.");

        return dispatcher.Send(new SuggestBookSynopsis(bookId, payload.Text), ct);
    }
}
