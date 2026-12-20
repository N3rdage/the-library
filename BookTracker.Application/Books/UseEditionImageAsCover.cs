using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>Makes one of an Edition's images its cover: copies the image's URL
/// into <c>Edition.CoverUrl</c> as the owner's own photo, through the same
/// domain method as <see cref="SetEditionCover"/>. The image stays in the
/// list.</summary>
public sealed record UseEditionImageAsCover(int EditionId, int ImageId) : ICommand;

public sealed class UseEditionImageAsCoverHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<UseEditionImageAsCover>
{
    public async Task HandleAsync(UseEditionImageAsCover command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var edition = await EditionImageLoading.LoadEditionAsync(db, command.EditionId, ct);
        EditionImageLoading.EnsureImage(edition, command.ImageId);

        var image = edition.Images.First(i => i.Id == command.ImageId);
        edition.SetCover(image.Url, userSupplied: true);
        await db.SaveChangesAsync(ct);
    }
}
