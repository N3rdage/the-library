using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Covers;

/// <summary>How many live books other than <paramref name="BookId"/> have an
/// edition, not user-supplied, whose recorded cover hash is
/// <paramref name="Sha256"/> for the cover URL the edition has now. A hash
/// recorded for a URL the edition no longer has never counts, and editions of
/// a soft-deleted book are not counted.</summary>
public sealed record GetSameCoverImageBookCount(int BookId, string Sha256) : IQuery<int>;

public sealed class GetSameCoverImageBookCountHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetSameCoverImageBookCount, int>
{
    public async Task<int> HandleAsync(GetSameCoverImageBookCount query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        return await db.Books.AsNoTracking()
            .Where(b => b.Id != query.BookId)
            .SelectMany(b => b.Editions)
            .Where(e => !e.IsUserSupplied
                && db.CoverImageHashes.Any(h => h.EditionId == e.Id && h.Url == e.CoverUrl && h.Sha256 == query.Sha256))
            .Select(e => e.BookId)
            .Distinct()
            .CountAsync(ct);
    }
}
