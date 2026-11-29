using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Covers;

/// <summary>The cover tidy-up's record that it downloaded edition
/// <paramref name="EditionId"/>'s cover from <paramref name="Url"/> and the
/// bytes hash to <paramref name="Sha256"/> (upper-case hex). One row per
/// edition: an earlier record, whatever its URL, is overwritten.</summary>
public sealed record RecordCoverImageHash(int EditionId, string Url, string Sha256) : ICommand;

public sealed class RecordCoverImageHashHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<RecordCoverImageHash>
{
    public async Task HandleAsync(RecordCoverImageHash command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var hash = await db.CoverImageHashes.FirstOrDefaultAsync(h => h.EditionId == command.EditionId, ct);
        if (hash is null)
            db.CoverImageHashes.Add(new CoverImageHash(command.EditionId, command.Url, command.Sha256));
        else
            hash.Record(command.Url, command.Sha256);
        await db.SaveChangesAsync(ct);
    }
}
