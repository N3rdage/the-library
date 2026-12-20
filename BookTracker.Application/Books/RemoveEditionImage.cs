using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>Removes one of an Edition's images and closes the gap in their
/// order. Returns the removed image's URL so the caller can delete the stored
/// file, or null when an Edition's cover or a Book's default cover still uses
/// that URL (an image can be made the cover), in which case the file must stay.</summary>
public sealed record RemoveEditionImage(int EditionId, int ImageId) : ICommand<string?>;

public sealed class RemoveEditionImageHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<RemoveEditionImage, string?>
{
    public async Task<string?> HandleAsync(RemoveEditionImage command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var edition = await EditionImageLoading.LoadEditionAsync(db, command.EditionId, ct);
        EditionImageLoading.EnsureImage(edition, command.ImageId);

        var removed = edition.RemoveImage(command.ImageId);
        await db.SaveChangesAsync(ct);

        var url = removed.Url;
        var inUse = await db.Editions.AnyAsync(e => e.CoverUrl == url, ct)
            || await db.Books.IgnoreQueryFilters().AnyAsync(b => b.DefaultCoverArtUrl == url, ct);
        return inUse ? null : url;
    }
}
