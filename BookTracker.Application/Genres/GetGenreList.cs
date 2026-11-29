using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Genres;

// Read-model for the /genres page: every genre by name, flat, with the number
// of works carrying it and the number of sub-genres directly under it. The page
// nests the rows by ParentGenreId.
public sealed record GetGenreList : IQuery<IReadOnlyList<GenreListItem>>;

public record GenreListItem(int Id, string Name, int? ParentGenreId, int WorkCount, int ChildCount);

public sealed class GetGenreListHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetGenreList, IReadOnlyList<GenreListItem>>
{
    public async Task<IReadOnlyList<GenreListItem>> HandleAsync(GetGenreList query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        // OrderBy before Select, as in GetPublisherList: EF can't order on a
        // record projection whose constructor holds navigation aggregates.
        return await db.Genres
            .AsNoTracking()
            .OrderBy(g => g.Name)
            .Select(g => new GenreListItem(g.Id, g.Name, g.ParentGenreId, g.Works.Count, g.Children.Count))
            .ToListAsync(ct);
    }
}
