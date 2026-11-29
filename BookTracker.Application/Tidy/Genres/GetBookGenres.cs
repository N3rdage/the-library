using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>One book as the genre tidy-up examines it: its title, category
/// and works, in display order, with their genre ids. Null when the book is
/// gone. Subtitle and Author are the first work's (lead Author-role name),
/// since the AI prompt takes one.</summary>
public sealed record GetBookGenres(int BookId) : IQuery<BookGenreDetail?>;

public sealed record BookGenreDetail(
    int BookId, string Title, bool NonFiction, string? Subtitle, string Author,
    IReadOnlyList<WorkGenres> Works);

public sealed class GetBookGenresHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookGenres, BookGenreDetail?>
{
    public async Task<BookGenreDetail?> HandleAsync(GetBookGenres query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var book = await db.Books.AsNoTracking()
            .Where(b => b.Id == query.BookId)
            .Select(b => new { b.Title, b.Category })
            .FirstOrDefaultAsync(ct);
        if (book is null) return null;

        var works = await db.Books.AsNoTracking()
            .Where(b => b.Id == query.BookId)
            .SelectMany(b => b.BookWorks)
            .OrderBy(bw => bw.Order).ThenBy(bw => bw.WorkId)
            .Select(bw => new
            {
                bw.WorkId,
                bw.Work.Subtitle,
                Author = bw.Work.WorkAuthors
                    .Where(wa => wa.Role == AuthorRole.Author)
                    .OrderBy(wa => wa.Order)
                    .Select(wa => wa.Author.Name)
                    .FirstOrDefault(),
                GenreIds = bw.Work.Genres.Select(g => g.Id).ToList(),
            })
            .ToListAsync(ct);

        return new BookGenreDetail(
            query.BookId, book.Title, book.Category == BookCategory.NonFiction,
            works.FirstOrDefault()?.Subtitle, works.FirstOrDefault()?.Author ?? "",
            works.Select(w => new WorkGenres(w.WorkId, w.GenreIds.Order().ToList())).ToList());
    }
}
