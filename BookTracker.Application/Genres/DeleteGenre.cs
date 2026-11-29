using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Genres;

/// <summary>Deletes a genre nothing uses: on no work and the parent of no other
/// genre. Otherwise refuses with a user-facing message saying why. Touches no
/// book, since a genre on no work is on no book.</summary>
public sealed record DeleteGenre(int GenreId) : ICommand<GenreAdminResult>;

public sealed class DeleteGenreHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<DeleteGenre, GenreAdminResult>
{
    public async Task<GenreAdminResult> HandleAsync(DeleteGenre command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var genre = await db.Genres.FirstOrDefaultAsync(g => g.Id == command.GenreId, ct);
        if (genre is null) return GenreAdminResult.NotFound;

        var works = await db.Works.CountAsync(w => w.Genres.Any(g => g.Id == command.GenreId), ct);
        var children = await db.Genres.CountAsync(g => g.ParentGenreId == command.GenreId, ct);

        if (works > 0 || children > 0)
        {
            var reasons = new List<string>();
            if (works > 0) reasons.Add($"is on {works} work{(works == 1 ? "" : "s")}");
            if (children > 0) reasons.Add($"has {children} sub-genre{(children == 1 ? "" : "s")}");
            return GenreAdminResult.Error(
                $"\"{genre.Name}\" {string.Join(" and ", reasons)}, so it can't be deleted. Merge it into another genre instead.");
        }

        db.Genres.Remove(genre);
        await db.SaveChangesAsync(ct);
        return GenreAdminResult.Ok($"Deleted \"{genre.Name}\".");
    }
}
