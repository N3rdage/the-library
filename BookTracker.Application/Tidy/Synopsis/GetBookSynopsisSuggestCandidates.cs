using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>The ids, in order, of every live book with no synopsis that is
/// plausibly particular as an object: it holds two or more works (an omnibus,
/// collection or anthology), or one work whose title differs from the book's
/// (trimmed, ignoring case). A single-work book of the same title is left out,
/// since it shows its work's synopsis. A book with a waiting
/// <c>BookSynopsisSuggest</c> proposal, or a rejected one, is left out too, so
/// a rejected suggestion is not paid for again and a waiting one not
/// twice.</summary>
public sealed record GetBookSynopsisSuggestCandidates : IQuery<IReadOnlyList<int>>;

public sealed class GetBookSynopsisSuggestCandidatesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookSynopsisSuggestCandidates, IReadOnlyList<int>>
{
    public async Task<IReadOnlyList<int>> HandleAsync(GetBookSynopsisSuggestCandidates query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await Candidates(db).OrderBy(b => b.Id).Select(b => b.Id).ToListAsync(ct);
    }

    /// <summary>The candidate filter, shared with
    /// <see cref="GetBookSynopsisSuggestFacts"/>; the soft-delete filter on
    /// <c>db.Books</c> keeps out deleted books.</summary>
    internal static IQueryable<Book> Candidates(BookTrackerDbContext db) =>
        db.Books.AsNoTracking()
            .Where(b => b.Synopsis == null && b.SynopsisSource == SynopsisSource.None)
            .Where(b => b.BookWorks.Count() >= 2
                || (b.BookWorks.Count() == 1
                    && b.BookWorks.Any(bw => bw.Work.Title.Trim().ToLower() != b.Title.Trim().ToLower())))
            .Where(b => !db.TidyProposals.Any(p => p.Kind == TidyProposalKind.BookSynopsisSuggest
                && p.SubjectKey == "book:" + b.Id
                && (p.State == TidyProposalState.Waiting || p.State == TidyProposalState.Rejected)));
}
