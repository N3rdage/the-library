using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>Removes one of an Edition's images and closes the gap in their
/// order. Returns the removed image's URL so the caller can delete the stored
/// file.</summary>
public sealed record RemoveEditionImage(int EditionId, int ImageId) : ICommand<string>;

public sealed class RemoveEditionImageHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<RemoveEditionImage, string>
{
    public async Task<string> HandleAsync(RemoveEditionImage command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var edition = await EditionImageLoading.LoadEditionAsync(db, command.EditionId, ct);
        EditionImageLoading.EnsureImage(edition, command.ImageId);

        var removed = edition.RemoveImage(command.ImageId);
        await db.SaveChangesAsync(ct);
        return removed.Url;
    }
}
