using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Covers;

/// <summary>Deletes the recorded cover hashes whose edition is gone. Books are
/// read through the soft-delete filter, so the hashes of a soft-deleted book's
/// editions go too.</summary>
public sealed record SweepCoverImageHashes : ICommand;

public sealed class SweepCoverImageHashesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<SweepCoverImageHashes>
{
    public async Task HandleAsync(SweepCoverImageHashes command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.CoverImageHashes
            .Where(h => !db.Books.SelectMany(b => b.Editions).Any(e => e.Id == h.EditionId))
            .ExecuteDeleteAsync(ct);
    }
}
