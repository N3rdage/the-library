using System.Globalization;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

// Read-model for the Library flat book list — filtered, sorted, paginated.
// Relocated from BookListViewModel.LoadBooksAsync in PR6b-4. Returns the
// requested page's items plus the totals and the (possibly clamped) effective
// page, so the VM can write a corrected page back to the URL.
public sealed record GetLibraryBooks(LibraryFilter Filter, int Page) : IQuery<LibraryBooksResult>
{
    public const int PageSize = 20;
}

public record LibraryBooksResult(
    IReadOnlyList<BookListItem> Books, int TotalCount, int TotalPages, int Page);

public sealed class GetLibraryBooksHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetLibraryBooks, LibraryBooksResult>
{
    public async Task<LibraryBooksResult> HandleAsync(GetLibraryBooks query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var f = query.Filter;
        var filtered = LibraryBookQuery.Filtered(db, f);

        var totalCount = await filtered.CountAsync(ct);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)GetLibraryBooks.PageSize));
        var page = query.Page > totalPages ? totalPages : query.Page;

        // Filtering to a single series sorts by that series' reading order rather
        // than DateAdded — reading order is the whole point of looking at a
        // series (the replacement for the retired Series grouping, TODO #53c).
        // Every other view keeps newest-first.
        IQueryable<Book> ordered = LibraryFilter.IsSpecificSeries(f.SeriesId)
            ? filtered
                .OrderBy(b => b.SeriesOrder ?? int.MaxValue)
                .ThenBy(b => b.Title)
            : filtered.OrderByDescending(b => b.DateAdded);

        // Project the page in SQL — pull only the scalars + the small per-Work
        // author/genre name lists and the tag names, instead of hydrating the
        // Book→Works→{WorkAuthors,Genres}+Tags graph (the old TD-2 cartesian).
        // The display computations (single-Work subtitle, distinct author join,
        // distinct genres) run over the materialised projection below, identical
        // to the old in-memory map.
        var raw = await ordered
            .Skip((page - 1) * GetLibraryBooks.PageSize)
            .Take(GetLibraryBooks.PageSize)
            .Select(b => new
            {
                b.Id,
                b.Title,
                b.DefaultCoverArtUrl,
                b.Status,
                b.Rating,
                WorksCount = b.Works.Count,
                Works = b.Works.Select(w => new
                {
                    w.Subtitle,
                    Authors = w.WorkAuthors
                        .Where(wa => wa.Role == AuthorRole.Author)
                        .OrderBy(wa => wa.Order)
                        .Select(wa => wa.Author.Name)
                        .ToList(),
                    Genres = w.Genres.Select(g => g.Name).ToList(),
                }).ToList(),
                Tags = b.Tags.Select(t => t.Name).ToList(),
                LentTo = b.Editions
                    .SelectMany(e => e.Copies)
                    .SelectMany(c => c.Loans)
                    .Where(l => l.ReturnedOn == null)
                    .OrderBy(l => l.Id)
                    .Select(l => l.BorrowerName)
                    .FirstOrDefault(),
                // The most recent removal among the copies; only the removed
                // view renders it, so the in-collection views skip the subquery.
                LastRemoval = f.ShowRemoved
                    ? b.Editions
                        .SelectMany(e => e.Copies)
                        .Where(c => c.Disposition != CopyDisposition.Owned)
                        .OrderByDescending(c => c.RemovedOn)
                        .ThenByDescending(c => c.Id)
                        .Select(c => new { c.Disposition, c.RemovedOn })
                        .FirstOrDefault()
                    : null,
            })
            .ToListAsync(ct);

        // A book of several lead authors reads "Various authors (N)", N the distinct
        // names, rather than every contributor; Book detail names them.
        var pageIds = raw.Select(b => b.Id).ToList();
        var variousIds = (await db.Books.AsNoTracking()
            .Where(b => pageIds.Contains(b.Id))
            .Where(LibraryBookQuery.HasVariousAuthors)
            .Select(b => b.Id)
            .ToListAsync(ct)).ToHashSet();

        var items = raw.Select(b => new BookListItem(
            b.Id,
            b.Title,
            // Subtitle only renders for single-Work books — for collections the
            // inner-Work subtitle would be an arbitrary story's, which reads as noise.
            b.WorksCount == 1 ? b.Works[0].Subtitle : null,
            // Comma-join unique author names across all Works (each Work's authors
            // already ordered by Order in SQL). List views stay uniform; the " & "
            // formatter is reserved for single-Work surfaces.
            AuthorLine(b.Works.SelectMany(w => w.Authors).Distinct().ToList(), variousIds.Contains(b.Id)),
            b.DefaultCoverArtUrl,
            b.Status,
            b.Rating,
            b.WorksCount,
            b.Works.SelectMany(w => w.Genres).Distinct().ToList(),
            b.Tags,
            b.LentTo,
            b.LastRemoval is { } r
                ? r.RemovedOn is { } on
                    ? $"{r.Disposition} {on.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}"
                    : r.Disposition.ToString()
                : null)).ToList();

        return new LibraryBooksResult(items, totalCount, totalPages, page);
    }

    internal static string AuthorLine(List<string> names, bool various) =>
        various ? $"{GroupRow.VariousLabel} ({names.Count})" : string.Join(", ", names);
}
