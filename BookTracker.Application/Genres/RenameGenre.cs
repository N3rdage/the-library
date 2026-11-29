using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Genres;

/// <summary>Renames a genre to the trimmed name. Refuses a blank, over-long or
/// taken name (another genre's, compared case-insensitively; a change of case on
/// the genre's own name is allowed). Bumps no <c>Book.UpdatedAt</c>: only the
/// Genre row changes, no work's genre links do, and the catalogue snapshot
/// Bookshelf syncs carries no genres.</summary>
public sealed record RenameGenre(int GenreId, string NewName) : ICommand<GenreAdminResult>;

public sealed class RenameGenreHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<RenameGenre, GenreAdminResult>
{
    public async Task<GenreAdminResult> HandleAsync(RenameGenre command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var genre = await db.Genres.FirstOrDefaultAsync(g => g.Id == command.GenreId, ct);
        if (genre is null) return GenreAdminResult.NotFound;

        try
        {
            genre.Rename(command.NewName);
        }
        catch (DomainRuleException ex)
        {
            return GenreAdminResult.Error(ex.Message);
        }

        if (await GenreNameGuard.IsTakenAsync(db, genre.Name, excludeId: genre.Id, ct))
            return GenreAdminResult.Error(GenreNameGuard.TakenMessage(genre.Name));

        await db.SaveChangesAsync(ct);
        return GenreAdminResult.Ok($"Renamed to \"{genre.Name}\".");
    }
}
