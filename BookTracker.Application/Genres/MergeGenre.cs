using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Genres;

/// <summary>Merges the source genre into the target: every work carrying the
/// source carries the target instead (never twice), the source's sub-genres
/// move under the target, then the source is deleted. Refuses a merge into the
/// source itself or into one of its descendants (see <c>Genre.MergeInto</c>).
/// The genre links are written through <c>Work.SetGenres</c>, so
/// <c>BookUpdatedAtInterceptor</c> bumps every book holding a moved work.</summary>
public sealed record MergeGenre(int SourceGenreId, int TargetGenreId) : ICommand<GenreAdminResult>;

public sealed class MergeGenreHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<MergeGenre, GenreAdminResult>
{
    public async Task<GenreAdminResult> HandleAsync(MergeGenre command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        // The whole list, small and bounded, so the descendant check walks a
        // fully loaded hierarchy and the source's children are tracked.
        var genres = await db.Genres.ToListAsync(ct);
        var source = genres.FirstOrDefault(g => g.Id == command.SourceGenreId);
        var target = genres.FirstOrDefault(g => g.Id == command.TargetGenreId);
        if (source is null || target is null) return GenreAdminResult.NotFound;

        // Books come along so the interceptor finds each moved work's books
        // without a query of its own.
        var works = await db.Works
            .Where(w => w.Genres.Any(g => g.Id == source.Id))
            .Include(w => w.Genres)
            .Include(w => w.Books)
            .ToListAsync(ct);
        var childCount = source.Children.Count;

        try
        {
            source.MergeInto(target, works);
        }
        catch (DomainRuleException ex)
        {
            return GenreAdminResult.Error(ex.Message);
        }

        db.Genres.Remove(source);
        await db.SaveChangesAsync(ct);

        var moved = $"{works.Count} work{(works.Count == 1 ? "" : "s")}";
        var children = childCount == 0
            ? ""
            : $" and {childCount} sub-genre{(childCount == 1 ? "" : "s")}";
        return GenreAdminResult.Ok(
            $"Merged \"{source.Name}\" into \"{target.Name}\" ({moved}{children} moved).");
    }
}
