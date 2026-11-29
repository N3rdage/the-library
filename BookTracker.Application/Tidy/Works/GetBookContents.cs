using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Works;

/// <summary>One book as the missing-works tidy-up examines it: its works in
/// the book's order, and the first work's subtitle, lead Author-role name and
/// genre ids (what a work added to the book takes). Null when the book is
/// gone.</summary>
public sealed record GetBookContents(int BookId) : IQuery<BookContents?>;

public sealed record BookContentsWork(int WorkId, string Title, IReadOnlyList<string> Authors);

public sealed record BookContents(
    int BookId, string Title, string? Subtitle, string Author,
    IReadOnlyList<BookContentsWork> Works, IReadOnlyList<int> FirstWorkGenreIds);

public sealed class GetBookContentsHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookContents, BookContents?>
{
    public async Task<BookContents?> HandleAsync(GetBookContents query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var title = await db.Books.AsNoTracking()
            .Where(b => b.Id == query.BookId)
            .Select(b => b.Title)
            .FirstOrDefaultAsync(ct);
        if (title is null) return null;

        var works = await db.Books.AsNoTracking()
            .Where(b => b.Id == query.BookId)
            .SelectMany(b => b.BookWorks)
            .OrderBy(bw => bw.Order).ThenBy(bw => bw.WorkId)
            .Select(bw => new
            {
                bw.WorkId,
                bw.Work.Title,
                bw.Work.Subtitle,
                Authors = bw.Work.WorkAuthors
                    .Where(wa => wa.Role == AuthorRole.Author)
                    .OrderBy(wa => wa.Order)
                    .Select(wa => wa.Author.Name)
                    .ToList(),
                GenreIds = bw.Work.Genres.Select(g => g.Id).ToList(),
            })
            .ToListAsync(ct);

        var first = works.FirstOrDefault();
        return new BookContents(
            query.BookId, title, first?.Subtitle, first?.Authors.FirstOrDefault() ?? "",
            works.Select(w => new BookContentsWork(w.WorkId, w.Title, w.Authors)).ToList(),
            first?.GenreIds.Order().ToList() ?? []);
    }
}
