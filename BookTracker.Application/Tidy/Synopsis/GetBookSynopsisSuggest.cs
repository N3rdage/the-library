using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>One book as the missing-synopsis suggestion examines it: its title
/// and, in the book's work order, its works with no synopsis, that have no
/// waiting or rejected <c>WorkSynopsisSuggest</c> proposal, and whose lowest
/// live book id is this book's (see <see cref="GetSynopsisSuggestCandidates"/>),
/// each with the facts the library holds about it. Null when the book is
/// gone.</summary>
public sealed record GetBookSynopsisSuggest(int BookId) : IQuery<BookSynopsisSuggest?>;

/// <summary>What the library holds about a work with no synopsis: title,
/// subtitle, its authors in order, the first-published year, the series of
/// the book it is examined through and the book's place in it (the display
/// label when there is one), and its genre names by name.</summary>
public sealed record SynopsisSuggestWork(
    int WorkId,
    string Title,
    string? Subtitle,
    IReadOnlyList<string> Authors,
    int? FirstPublishedYear,
    string? SeriesName,
    string? SeriesPosition,
    IReadOnlyList<string> Genres);

public sealed record BookSynopsisSuggest(int BookId, string Title, IReadOnlyList<SynopsisSuggestWork> Works);

public sealed class GetBookSynopsisSuggestHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookSynopsisSuggest, BookSynopsisSuggest?>
{
    public async Task<BookSynopsisSuggest?> HandleAsync(GetBookSynopsisSuggest query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var book = await db.Books.AsNoTracking()
            .Where(b => b.Id == query.BookId)
            .Select(b => new
            {
                b.Title,
                SeriesName = b.Series == null ? null : b.Series.Name,
                b.SeriesOrder,
                b.SeriesOrderDisplay,
            })
            .FirstOrDefaultAsync(ct);
        if (book is null) return null;

        var rows = await db.Books.AsNoTracking()
            .Where(b => b.Id == query.BookId)
            .SelectMany(b => b.BookWorks)
            .Where(bw => bw.Work.Synopsis == null && bw.Work.SynopsisSource == SynopsisSource.None)
            .Where(bw => !db.TidyProposals.Any(p => p.Kind == TidyProposalKind.WorkSynopsisSuggest
                && p.SubjectKey == "work:" + bw.WorkId
                && (p.State == TidyProposalState.Waiting || p.State == TidyProposalState.Rejected)))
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
                FirstPublishedYear = bw.Work.FirstPublishedDate == null ? (int?)null : bw.Work.FirstPublishedDate.Value.Year,
                Genres = bw.Work.Genres.OrderBy(g => g.Name).Select(g => g.Name).ToList(),
            })
            .ToListAsync(ct);
        if (rows.Count == 0) return new BookSynopsisSuggest(query.BookId, book.Title, []);

        // The lowest live book each work is in, read through db.Books so the
        // soft-delete filter applies.
        var workIds = rows.Select(w => w.WorkId).ToList();
        var firstBooks = await db.Books.AsNoTracking()
            .SelectMany(b => b.BookWorks)
            .Where(bw => workIds.Contains(bw.WorkId))
            .GroupBy(bw => bw.WorkId)
            .Select(g => new { WorkId = g.Key, FirstBookId = g.Min(bw => bw.BookId) })
            .ToDictionaryAsync(x => x.WorkId, x => x.FirstBookId, ct);

        var position = book.SeriesName is null ? null
            : !string.IsNullOrWhiteSpace(book.SeriesOrderDisplay) ? book.SeriesOrderDisplay
            : book.SeriesOrder?.ToString(System.Globalization.CultureInfo.InvariantCulture);

        return new BookSynopsisSuggest(
            query.BookId, book.Title,
            rows.Where(w => firstBooks.GetValueOrDefault(w.WorkId) == query.BookId)
                .Select(w => new SynopsisSuggestWork(
                    w.WorkId, w.Title, w.Subtitle, w.Authors, w.FirstPublishedYear,
                    book.SeriesName, position, w.Genres))
                .ToList());
    }
}
