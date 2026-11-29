using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>Every work with no synopsis that is in a live book, with the lowest
/// id among the live books it is in, by work id. A work with a waiting
/// <c>WorkSynopsisSuggest</c> proposal, or a rejected one, is left out, so a
/// rejected suggestion is not paid for again and a waiting one not twice. A
/// work in several books is examined through that first book only, so it
/// costs one model call per run.</summary>
public sealed record GetSynopsisSuggestCandidates : IQuery<IReadOnlyList<SynopsisSuggestCandidate>>;

public sealed record SynopsisSuggestCandidate(int WorkId, int FirstBookId);

public sealed class GetSynopsisSuggestCandidatesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetSynopsisSuggestCandidates, IReadOnlyList<SynopsisSuggestCandidate>>
{
    public async Task<IReadOnlyList<SynopsisSuggestCandidate>> HandleAsync(GetSynopsisSuggestCandidates query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var rows = await db.Books.AsNoTracking()
            .SelectMany(b => b.BookWorks)
            .Where(bw => bw.Work.Synopsis == null && bw.Work.SynopsisSource == SynopsisSource.None)
            .Where(bw => !db.TidyProposals.Any(p => p.Kind == TidyProposalKind.WorkSynopsisSuggest
                && p.SubjectKey == "work:" + bw.WorkId
                && (p.State == TidyProposalState.Waiting || p.State == TidyProposalState.Rejected)))
            .GroupBy(bw => bw.WorkId)
            .Select(g => new { WorkId = g.Key, FirstBookId = g.Min(bw => bw.BookId) })
            .ToListAsync(ct);

        return rows
            .Select(r => new SynopsisSuggestCandidate(r.WorkId, r.FirstBookId))
            .OrderBy(c => c.WorkId)
            .ToList();
    }
}
