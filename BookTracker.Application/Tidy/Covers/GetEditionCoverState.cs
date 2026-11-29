using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Covers;

/// <summary>An edition's cover as the cover applier needs it: the edition and
/// its book, the edition's cover URL, whether it is a photo of the user's own,
/// and the book's default cover. Null when the edition is gone or its book is
/// soft-deleted.</summary>
public sealed record GetEditionCoverState(int EditionId) : IQuery<EditionCoverState?>;

public sealed record EditionCoverState(
    int EditionId, int BookId, string? CoverUrl, bool IsUserSupplied, string? BookDefaultCoverArtUrl);

public sealed class GetEditionCoverStateHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetEditionCoverState, EditionCoverState?>
{
    public async Task<EditionCoverState?> HandleAsync(GetEditionCoverState query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        return await db.Books.AsNoTracking()
            .SelectMany(b => b.Editions.Where(e => e.Id == query.EditionId),
                (b, e) => new EditionCoverState(e.Id, b.Id, e.CoverUrl, e.IsUserSupplied, b.DefaultCoverArtUrl))
            .FirstOrDefaultAsync(ct);
    }
}
