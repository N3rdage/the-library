using System.Globalization;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>What the library holds about one book the book-synopsis
/// suggestion examines, or null when the book is gone or no longer a
/// candidate (see <see cref="GetBookSynopsisSuggestCandidates"/>).</summary>
public sealed record GetBookSynopsisSuggestFacts(int BookId) : IQuery<BookSynopsisSuggestBook?>;

/// <summary>One of the book's works: title, its authors in order and the
/// first-published year.</summary>
public sealed record BookSynopsisSuggestWork(string Title, IReadOnlyList<string> Authors, int? FirstPublishedYear);

/// <summary>A book with no synopsis: its title, how many works it holds and
/// the first <see cref="MaxWorks"/> of them in the book's order, its series
/// and place in it (the display label when there is one), and its editions'
/// publishers and formats, each once.</summary>
public sealed record BookSynopsisSuggestBook(
    int BookId,
    string Title,
    int WorkCount,
    IReadOnlyList<BookSynopsisSuggestWork> Works,
    string? SeriesName,
    string? SeriesPosition,
    IReadOnlyList<string> Publishers,
    IReadOnlyList<string> Formats)
{
    /// <summary>The most works sent, keeping a large anthology's prompt small.</summary>
    public const int MaxWorks = 12;
}

public sealed class GetBookSynopsisSuggestFactsHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookSynopsisSuggestFacts, BookSynopsisSuggestBook?>
{
    public async Task<BookSynopsisSuggestBook?> HandleAsync(GetBookSynopsisSuggestFacts query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var book = await GetBookSynopsisSuggestCandidatesHandler.Candidates(db)
            .Where(b => b.Id == query.BookId)
            .Select(b => new
            {
                b.Title,
                WorkCount = b.BookWorks.Count(),
                Works = b.BookWorks
                    .OrderBy(bw => bw.Order).ThenBy(bw => bw.WorkId)
                    .Take(BookSynopsisSuggestBook.MaxWorks)
                    .Select(bw => new
                    {
                        bw.Work.Title,
                        Authors = bw.Work.WorkAuthors
                            .Where(wa => wa.Role == AuthorRole.Author)
                            .OrderBy(wa => wa.Order)
                            .Select(wa => wa.Author.Name)
                            .ToList(),
                        FirstPublishedYear = bw.Work.FirstPublishedDate == null ? (int?)null : bw.Work.FirstPublishedDate.Value.Year,
                    })
                    .ToList(),
                SeriesName = b.Series == null ? null : b.Series.Name,
                b.SeriesOrder,
                b.SeriesOrderDisplay,
                Publishers = b.Editions.Where(e => e.Publisher != null).Select(e => e.Publisher!.Name).ToList(),
                Formats = b.Editions.Select(e => e.Format).ToList(),
            })
            .FirstOrDefaultAsync(ct);
        if (book is null) return null;

        var position = book.SeriesName is null ? null
            : !string.IsNullOrWhiteSpace(book.SeriesOrderDisplay) ? book.SeriesOrderDisplay
            : book.SeriesOrder?.ToString(CultureInfo.InvariantCulture);

        return new BookSynopsisSuggestBook(
            query.BookId, book.Title, book.WorkCount,
            book.Works.Select(w => new BookSynopsisSuggestWork(w.Title, w.Authors, w.FirstPublishedYear)).ToList(),
            book.SeriesName, position,
            book.Publishers.Distinct().Order(StringComparer.Ordinal).ToList(),
            book.Formats.Distinct().Order().Select(f => f.ToString()).ToList());
    }
}
