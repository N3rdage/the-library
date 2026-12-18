using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Series;

/// <summary>Reads the cover addresses the cover mirror has not taken for the given books:
/// one row per current <see cref="CoverMirrorState"/> on a book's own cover or on one of its
/// editions' covers. A state only counts while its URL is still the target's stored cover
/// URL; a stale one (the cover has since changed) is left out. Ordered by book, then target.
/// An empty list of books answers empty without reading the database.</summary>
public sealed record CoverRefusalsForBooks(IReadOnlyList<int> BookIds)
    : IQuery<IReadOnlyList<CoverRefusal>>;

public sealed record CoverRefusal(
    int BookId, CoverMirrorTarget Target, string Url, CoverMirrorOutcome Outcome,
    int Attempts, DateTime NextAttemptUtc);

public sealed class CoverRefusalsForBooksHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<CoverRefusalsForBooks, IReadOnlyList<CoverRefusal>>
{
    public async Task<IReadOnlyList<CoverRefusal>> HandleAsync(
        CoverRefusalsForBooks query, CancellationToken ct = default)
    {
        var ids = query.BookIds.Distinct().ToList();
        if (ids.Count == 0) return [];

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var bookRows = await (
            from s in db.CoverMirrorStates.AsNoTracking()
            join b in db.Books.AsNoTracking() on s.TargetId equals b.Id
            where s.Target == CoverMirrorTarget.Book && ids.Contains(b.Id) && s.Url == b.DefaultCoverArtUrl
            select new CoverRefusal(b.Id, s.Target, s.Url, s.LastOutcome, s.Attempts, s.NextAttemptUtc))
            .ToListAsync(ct);

        var editionRows = await (
            from s in db.CoverMirrorStates.AsNoTracking()
            join e in db.Editions.AsNoTracking() on s.TargetId equals e.Id
            where s.Target == CoverMirrorTarget.Edition && ids.Contains(e.BookId) && s.Url == e.CoverUrl
            select new CoverRefusal(e.BookId, s.Target, s.Url, s.LastOutcome, s.Attempts, s.NextAttemptUtc))
            .ToListAsync(ct);

        return bookRows.Concat(editionRows)
            .OrderBy(r => r.BookId).ThenBy(r => r.Target).ThenBy(r => r.Url, StringComparer.Ordinal)
            .ToList();
    }
}
