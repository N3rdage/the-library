using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Works;

/// <summary>Carries out an accepted <c>MissingWorks</c> proposal: adds the
/// payload's work to the book. A work on the book with the same normalised
/// title makes it a no-op, so applying twice adds once; otherwise a work
/// elsewhere in the library with the same title and first author is attached
/// with <see cref="AttachWorkToBook"/>; otherwise a new one is made with
/// <see cref="CreateWorkOnBook"/>, credited to the payload's authors (the
/// book's first work's when it has none), dated to the year when given, and
/// carrying the first work's genres. No author to credit is a domain refusal,
/// and a book or work that is gone by the time of the write is a not-found, so
/// nothing is reported as added that was not.</summary>
public sealed class MissingWorkApplier(IDispatcher dispatcher) : ITidyProposalApplier
{
    public TidyProposalKind Kind => TidyProposalKind.MissingWorks;

    public async Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct)
    {
        if (!MissingWorksSubject.TryParseBookId(proposal.SubjectKey, out var bookId))
            throw new DomainRuleException("This proposal does not name a book.");

        var payload = MissingWorkPayload.Parse(proposal.Payload)
            ?? throw new DomainRuleException("This proposal's work could not be read.");

        var book = await dispatcher.Query(new GetBookContents(bookId), ct)
            ?? throw new NotFoundException($"Book {bookId} not found.");

        var wanted = MissingWorksSubject.NormalizeTitle(payload.Title);
        if (book.Works.Any(w => MissingWorksSubject.NormalizeTitle(w.Title) == wanted)) return;

        var authors = payload.Authors.Count > 0 ? payload.Authors : book.Works.FirstOrDefault()?.Authors ?? [];

        var existing = await dispatcher.Query(new FindLibraryWork(payload.Title, authors.FirstOrDefault()), ct);
        if (existing is { } workId)
        {
            var attached = await dispatcher.Send(new AttachWorkToBook(bookId, workId), ct);
            if (attached is null) throw new NotFoundException($"Book {bookId} or work {workId} not found.");
            return;
        }

        var credited = authors.Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
        if (credited.Count == 0)
            throw new DomainRuleException("The work could not be added because it has no author to credit.");

        var year = payload.Year is >= 1 and <= 9999 ? payload.Year : null;
        var created = await dispatcher.Send(new CreateWorkOnBook(
            bookId, payload.Title.Trim(), null, credited, [],
            year is null ? null : new DateOnly(year.Value, 1, 1), DatePrecision.Year,
            book.FirstWorkGenreIds), ct);
        if (created is null) throw new NotFoundException($"Book {bookId} not found.");
    }
}
