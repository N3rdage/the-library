using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Series;

/// <summary>The placeholder volume a series holds at an order, if any: a live
/// book in that series at that order with one Work that no other book shares and
/// editions of which none carries an ISBN (what "Add a set" creates). The lowest
/// book id when several match; null when there is none.</summary>
public sealed record FindPlaceholderVolume(int SeriesId, int Order) : IQuery<PlaceholderVolume?>;

public sealed record PlaceholderVolume(int BookId, string Title, int Order);

public sealed class FindPlaceholderVolumeHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<FindPlaceholderVolume, PlaceholderVolume?>
{
    public async Task<PlaceholderVolume?> HandleAsync(FindPlaceholderVolume query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Books
            .AsNoTracking()
            .Where(b => b.SeriesId == query.SeriesId
                && b.SeriesOrder == query.Order
                && b.Works.Count == 1
                && b.Editions.Any()
                && !b.Editions.Any(e => e.Isbn != null)
                && !b.Works.Any(w => w.Books.Count > 1))
            .OrderBy(b => b.Id)
            .Select(b => new PlaceholderVolume(b.Id, b.Title, query.Order))
            .FirstOrDefaultAsync(ct);
    }
}
