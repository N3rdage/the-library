using System.Globalization;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>One book as the genre tidy-up examines it: its title, category
/// and works, in display order, with their genre ids. Null when the book is
/// gone. Subtitle and Author are the first work's (lead Author-role name),
/// since the AI prompt takes one. Synopsis is the book's own, else the first
/// work's; FirstPublishedYear is the first work's; SeriesName and
/// SeriesPosition (the display label when there is one) are the book's.</summary>
public sealed record GetBookGenres(int BookId) : IQuery<BookGenreDetail?>;

public sealed record BookGenreDetail(
    int BookId, string Title, bool NonFiction, string? Subtitle, string Author,
    string? Synopsis, int? FirstPublishedYear, string? SeriesName, string? SeriesPosition,
    IReadOnlyList<WorkGenres> Works);

/// <summary>What the genre suggestion judges one book from: its title,
/// subtitle, author, current genre names, synopsis, first-published year and
/// series with its place in it. Anything the library does not hold is null.</summary>
public sealed record BookGenresSuggestBook(
    string Title,
    string? Subtitle,
    string Author,
    IReadOnlyList<string> CurrentGenres,
    string? Synopsis,
    int? FirstPublishedYear,
    string? SeriesName,
    string? SeriesPosition);

public sealed class GetBookGenresHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookGenres, BookGenreDetail?>
{
    public async Task<BookGenreDetail?> HandleAsync(GetBookGenres query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var book = await db.Books.AsNoTracking()
            .Where(b => b.Id == query.BookId)
            .Select(b => new
            {
                b.Title,
                b.Category,
                b.Synopsis,
                SeriesName = b.Series == null ? null : b.Series.Name,
                b.SeriesOrder,
                b.SeriesOrderDisplay,
            })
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
                bw.Work.Synopsis,
                FirstPublishedYear = bw.Work.FirstPublishedDate == null ? (int?)null : bw.Work.FirstPublishedDate.Value.Year,
                Author = bw.Work.WorkAuthors
                    .Where(wa => wa.Role == AuthorRole.Author)
                    .OrderBy(wa => wa.Order)
                    .Select(wa => wa.Author.Name)
                    .FirstOrDefault(),
                GenreIds = bw.Work.Genres.Select(g => g.Id).ToList(),
            })
            .ToListAsync(ct);

        var first = works.FirstOrDefault();
        var position = book.SeriesName is null ? null
            : !string.IsNullOrWhiteSpace(book.SeriesOrderDisplay) ? book.SeriesOrderDisplay
            : book.SeriesOrder?.ToString(CultureInfo.InvariantCulture);

        return new BookGenreDetail(
            query.BookId, book.Title, book.Category == BookCategory.NonFiction,
            first?.Subtitle, first?.Author ?? "",
            string.IsNullOrWhiteSpace(book.Synopsis) ? first?.Synopsis : book.Synopsis,
            first?.FirstPublishedYear, book.SeriesName, position,
            works.Select(w => new WorkGenres(w.WorkId, w.GenreIds.Order().ToList())).ToList());
    }
}
