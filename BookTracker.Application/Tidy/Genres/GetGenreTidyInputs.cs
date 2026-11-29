using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>Every genre with its parent's id, for the tidy-up rules.</summary>
public sealed record GetTidyGenreTaxonomy : IQuery<IReadOnlyList<TaxonomyGenre>>;

public sealed class GetTidyGenreTaxonomyHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetTidyGenreTaxonomy, IReadOnlyList<TaxonomyGenre>>
{
    public async Task<IReadOnlyList<TaxonomyGenre>> HandleAsync(GetTidyGenreTaxonomy query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Genres.AsNoTracking()
            .OrderBy(g => g.Id)
            .Select(g => new TaxonomyGenre(g.Id, g.Name, g.ParentGenreId))
            .ToListAsync(ct);
    }
}

/// <summary>Every book's category and works' genre ids, by book id, so the
/// genre tidy-up can examine the books the rules flag first.</summary>
public sealed record GetBookGenreOverview : IQuery<IReadOnlyList<BookGenreOverviewRow>>;

public sealed record BookGenreOverviewRow(int BookId, bool NonFiction, IReadOnlyList<WorkGenres> Works);

public sealed class GetBookGenreOverviewHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookGenreOverview, IReadOnlyList<BookGenreOverviewRow>>
{
    public async Task<IReadOnlyList<BookGenreOverviewRow>> HandleAsync(GetBookGenreOverview query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Books.AsNoTracking()
            .OrderBy(b => b.Id)
            .Select(b => new
            {
                b.Id,
                b.Category,
                Works = b.Works.OrderBy(w => w.Id)
                    .Select(w => new { WorkId = w.Id, GenreIds = w.Genres.Select(g => g.Id).ToList() })
                    .ToList(),
            })
            .ToListAsync(ct);

        return rows
            .Select(r => new BookGenreOverviewRow(
                r.Id, r.Category == BookCategory.NonFiction,
                r.Works.Select(w => new WorkGenres(w.WorkId, w.GenreIds.Order().ToList())).ToList()))
            .ToList();
    }
}
