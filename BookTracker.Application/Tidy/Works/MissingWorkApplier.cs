using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy.Works;

/// <summary>Carries out an accepted <c>MissingWorks</c> proposal. An add puts
/// the payload's work on the book: a work on the book with the same normalised
/// title makes it a no-op, so applying twice adds once; a work on the book whose
/// title is near it (<see cref="NearTitleMatch"/>) is refused, since adding would
/// list the work twice, unless the payload says the examining pass judged it a
/// different work (<c>DistinctFromNear</c>); otherwise a work elsewhere in the library with the same
/// title and first author is attached with <see cref="AttachWorkToBook"/>;
/// otherwise a new one is made with <see cref="CreateWorkOnBook"/>, credited to
/// the payload's authors (the book's first work's when it has none), dated to the
/// year when given, and carrying the first work's genres. A correction renames
/// the named work on the book with <see cref="RenameWork"/>; it is a no-op when
/// a work on the book already has the new title, and a refusal when the work is
/// no longer on the book or another work in the library already has the new title
/// and author (those two belong together through Duplicates). No author to credit
/// is a domain refusal, and a book or work that is gone by the time of the write
/// is a not-found, so nothing is reported as done that was not.</summary>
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

        if (payload.CorrectsWorkId is { } targetId)
        {
            await CorrectAsync(book, payload, targetId, wanted, ct);
            return;
        }

        if (book.Works.Any(w => MissingWorksSubject.NormalizeTitle(w.Title) == wanted)) return;

        var payloadAuthor = payload.Authors.FirstOrDefault();
        var near = payload.DistinctFromNear == true ? null : book.Works.FirstOrDefault(w =>
            NearTitleMatch.IsNear(payload.Title, payloadAuthor, w.Title, w.Authors.FirstOrDefault()));
        if (near is not null)
            throw new DomainRuleException(
                $"The book already has \"{near.Title}\", which looks like the same work misspelt. " +
                "Run the tidy-up again for a correction, or fix the title on the book.");

        var authors = payload.Authors.Count > 0 ? payload.Authors : book.Works.FirstOrDefault()?.Authors ?? [];

        var existing = await dispatcher.Query(new FindLibraryWork(payload.Title, authors.FirstOrDefault()), ct);
        if (existing is { } workId)
        {
            var attached = await dispatcher.Send(new AttachWorkToBook(bookId, workId), ct);
            if (attached is null) throw new NotFoundException($"Book {bookId} or work {workId} not found.");
            return;
        }

        if (authors.Count == 0)
            throw new DomainRuleException("The work could not be added because it has no author to credit.");

        var year = payload.Year is >= 1 and <= 9999 ? payload.Year : null;
        var created = await dispatcher.Send(new CreateWorkOnBook(
            bookId, payload.Title.Trim(), null, authors, [],
            year is null ? null : new DateOnly(year.Value, 1, 1), DatePrecision.Year,
            book.FirstWorkGenreIds), ct);
        if (created is null) throw new NotFoundException($"Book {bookId} not found.");
    }

    private async Task CorrectAsync(BookContents book, MissingWorkPayload payload, int targetId, string wanted, CancellationToken ct)
    {
        var target = book.Works.FirstOrDefault(w => w.WorkId == targetId)
            ?? throw new DomainRuleException($"Work {targetId} is no longer on this book.");

        if (book.Works.Any(w => MissingWorksSubject.NormalizeTitle(w.Title) == wanted)) return;

        var other = await dispatcher.Query(new FindLibraryWork(payload.Title, target.Authors.FirstOrDefault()), ct);
        if (other is { } otherId && otherId != targetId)
            throw new DomainRuleException(
                $"Another work in the library already has the title \"{payload.Title.Trim()}\". " +
                "Merge the two from Duplicates instead of renaming this one.");

        await dispatcher.Send(new RenameWork(targetId, payload.CorrectsTitle ?? target.Title, payload.Title), ct);
    }
}
