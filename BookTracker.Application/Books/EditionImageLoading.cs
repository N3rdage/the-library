using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>Loads an Edition tracked with what its image rules read (its Images
/// and Copies), for the four edition-image handlers.</summary>
internal static class EditionImageLoading
{
    public static async Task<Edition> LoadEditionAsync(BookTrackerDbContext db, int editionId, CancellationToken ct) =>
        await db.Editions
            .Include(e => e.Images)
            .Include(e => e.Copies)
            .FirstOrDefaultAsync(e => e.Id == editionId, ct)
        ?? throw new NotFoundException($"Edition {editionId} not found.");

    /// <summary>Throws <see cref="NotFoundException"/> when the edition has no
    /// image <paramref name="imageId"/>.</summary>
    public static void EnsureImage(Edition edition, int imageId)
    {
        if (edition.Images.All(i => i.Id != imageId))
            throw new NotFoundException($"Image {imageId} not found on edition {edition.Id}.");
    }
}
