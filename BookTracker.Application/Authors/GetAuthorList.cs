using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Authors;

// Read-model for the /authors list. Per-row counts (works, books, series) roll
// up onto canonical rows — Stephen King's counts include Bachman titles when
// Bachman is an alias; alias rows show their own counts only.
//
// Counts come from the shared SQL-side AuthorRollups (close-out consolidation):
// canonical rows read the canonical rollup (own + aliases), alias rows read their
// own. IsUnused means no work credits the author in any role and no pen name
// points at it, so the page can offer to delete it. The list page does its own
// free-text / show-aliases / unused filtering in-memory over these rows.
public sealed record GetAuthorList : IQuery<IReadOnlyList<AuthorRow>>;

public record AuthorRow(
    int Id,
    string Name,
    int? CanonicalAuthorId,
    string? CanonicalName,
    IReadOnlyList<string> AliasNames,
    int WorkCount,
    int BookCount,
    int SeriesCount,
    bool IsUnused);

public sealed class GetAuthorListHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetAuthorList, IReadOnlyList<AuthorRow>>
{
    public async Task<IReadOnlyList<AuthorRow>> HandleAsync(GetAuthorList query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        // Projected (C5): the row scalars, the canonical's name and the alias
        // names — no Author entities. Alias names are sorted in memory below,
        // as before, so the ordering doesn't move to the SQL collation.
        var authorsRaw = await db.Authors
            .AsNoTracking()
            .OrderBy(a => a.Name)
            .Select(a => new
            {
                a.Id,
                a.Name,
                a.CanonicalAuthorId,
                CanonicalName = a.CanonicalAuthor == null ? null : a.CanonicalAuthor.Name,
                AliasNames = a.Aliases.Select(al => al.Name).ToList(),
                IsUnused = !a.WorkAuthors.Any() && !a.Aliases.Any(),
            })
            .ToListAsync(ct);

        // SQL-side per-author distinct counts (Author-role only). Canonical rows
        // read the rolled-up totals (own + aliases, summed); alias rows read their
        // own. An author with no Author-role works has no entry in either map →
        // 0s via the null-coalesce below.
        var perAuthor = await AuthorRollups.PerAuthorAsync(db, ct);
        var byCanonical = AuthorRollups.RollUpToCanonical(
            perAuthor, authorsRaw.Select(a => (a.Id, a.CanonicalAuthorId ?? a.Id)));

        var rows = new List<AuthorRow>(authorsRaw.Count);
        foreach (var a in authorsRaw)
        {
            var counts = AuthorRollups.SelectForDisplay(
                a.Id, a.CanonicalAuthorId ?? a.Id, byCanonical, perAuthor);

            rows.Add(new AuthorRow(
                a.Id,
                a.Name,
                a.CanonicalAuthorId,
                a.CanonicalName,
                a.AliasNames.OrderBy(n => n).ToList(),
                counts?.WorkCount ?? 0,
                counts?.BookCount ?? 0,
                counts?.SeriesCount ?? 0,
                a.IsUnused));
        }

        return rows;
    }
}
