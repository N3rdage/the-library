using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>Every work with a catalogue synopsis (Open Library, Google Books
/// or Trove) that is in a live book, with its text and the lowest id among the
/// live books it is in, by work id. A work with a waiting proposal, or a
/// rejected one (its synopsis is still from a catalogue), is left out. A work in several books is examined
/// through that first book only, so it costs one model call per run.</summary>
public sealed record GetSynopsisTidyCandidates : IQuery<IReadOnlyList<SynopsisTidyCandidate>>;

public sealed record SynopsisTidyCandidate(int WorkId, int FirstBookId, string Synopsis);

public sealed class GetSynopsisTidyCandidatesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetSynopsisTidyCandidates, IReadOnlyList<SynopsisTidyCandidate>>
{
    public async Task<IReadOnlyList<SynopsisTidyCandidate>> HandleAsync(GetSynopsisTidyCandidates query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var rows = await db.Books.AsNoTracking()
            .SelectMany(b => b.BookWorks)
            .Where(bw => bw.Work.Synopsis != null
                && (bw.Work.SynopsisSource == SynopsisSource.OpenLibrary
                    || bw.Work.SynopsisSource == SynopsisSource.GoogleBooks
                    || bw.Work.SynopsisSource == SynopsisSource.Trove))
            .Where(bw => !db.TidyProposals.Any(p => p.Kind == TidyProposalKind.WorkSynopsisTidy
                && p.SubjectKey == "work:" + bw.WorkId
                && (p.State == TidyProposalState.Waiting || p.State == TidyProposalState.Rejected)))
            .Select(bw => new { bw.WorkId, bw.BookId, Synopsis = bw.Work.Synopsis! })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => r.WorkId)
            .Select(g => new SynopsisTidyCandidate(g.Key, g.Min(r => r.BookId), g.First().Synopsis))
            .OrderBy(c => c.WorkId)
            .ToList();
    }
}
