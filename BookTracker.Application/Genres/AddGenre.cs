using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Genres;

/// <summary>Adds a genre with the trimmed name, at the top level or under
/// <see cref="ParentGenreId"/>. Refuses a blank, over-long or taken name and a
/// parent that no longer exists. A new genre has no descendants, so no parent
/// can make the hierarchy circular. Touches no book.</summary>
public sealed record AddGenre(string Name, int? ParentGenreId = null) : ICommand<GenreAdminResult>;

public sealed class AddGenreHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<AddGenre, GenreAdminResult>
{
    public async Task<GenreAdminResult> HandleAsync(AddGenre command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        Genre? parent = null;
        if (command.ParentGenreId is int parentId)
        {
            parent = await db.Genres.FirstOrDefaultAsync(g => g.Id == parentId, ct);
            if (parent is null) return GenreAdminResult.Error("The parent genre no longer exists.");
        }

        Genre genre;
        try
        {
            genre = Genre.Create(command.Name, parent);
        }
        catch (DomainRuleException ex)
        {
            return GenreAdminResult.Error(ex.Message);
        }

        if (await GenreNameGuard.IsTakenAsync(db, genre.Name, excludeId: null, ct))
            return GenreAdminResult.Error(GenreNameGuard.TakenMessage(genre.Name));

        db.Genres.Add(genre);
        await db.SaveChangesAsync(ct);
        return GenreAdminResult.Ok(parent is null
            ? $"Added \"{genre.Name}\"."
            : $"Added \"{genre.Name}\" under \"{parent.Name}\".");
    }
}
