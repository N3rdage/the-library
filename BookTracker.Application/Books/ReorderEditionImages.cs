using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>Puts an Edition's images in the order of <paramref name="OrderedImageIds"/>,
/// which must name each of them exactly once.</summary>
public sealed record ReorderEditionImages(int EditionId, IReadOnlyList<int> OrderedImageIds) : ICommand;

public sealed class ReorderEditionImagesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<ReorderEditionImages>
{
    public async Task HandleAsync(ReorderEditionImages command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var edition = await EditionImageLoading.LoadEditionAsync(db, command.EditionId, ct);

        edition.ReorderImages(command.OrderedImageIds);
        await db.SaveChangesAsync(ct);
    }
}
