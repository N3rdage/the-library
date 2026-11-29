using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Covers;

/// <summary>One book as the cover tidy-up examines it: its title, the first
/// work's first Author-role name, its default cover and only the editions
/// flagged for <see cref="CoverTidyFlag"/> reasons, by id. Null when the book
/// is gone.</summary>
public sealed record GetBookCoverEditions(int BookId) : IQuery<BookCoverEditions?>;

/// <summary>A flagged edition. <see cref="OtherBooks"/> is how many other live
/// books have an edition, not user-supplied, with the same cover URL; 0 unless the flag is
/// <see cref="CoverTidyFlag.SharedUrl"/>.</summary>
public sealed record CoverEdition(
    int EditionId, string? Isbn, BookFormat Format, string? CoverUrl, CoverTidyFlag Flag, int OtherBooks);

public sealed record BookCoverEditions(
    int BookId, string Title, string Author, string? DefaultCoverArtUrl, IReadOnlyList<CoverEdition> Editions);

public sealed class GetBookCoverEditionsHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookCoverEditions, BookCoverEditions?>
{
    public async Task<BookCoverEditions?> HandleAsync(GetBookCoverEditions query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var book = await db.Books.AsNoTracking()
            .Where(b => b.Id == query.BookId)
            .Select(b => new { b.Title, b.DefaultCoverArtUrl })
            .FirstOrDefaultAsync(ct);
        if (book is null) return null;

        var author = await db.Books.AsNoTracking()
            .Where(b => b.Id == query.BookId)
            .SelectMany(b => b.BookWorks)
            .OrderBy(bw => bw.Order).ThenBy(bw => bw.WorkId)
            .Take(1)
            .SelectMany(bw => bw.Work.WorkAuthors)
            .Where(wa => wa.Role == AuthorRole.Author)
            .OrderBy(wa => wa.Order)
            .Select(wa => wa.Author.Name)
            .FirstOrDefaultAsync(ct);

        var editions = await db.Books.AsNoTracking()
            .Where(b => b.Id == query.BookId)
            .SelectMany(b => b.Editions)
            .Where(e => !e.IsUserSupplied)
            .OrderBy(e => e.Id)
            .Select(e => new { e.Id, e.Isbn, e.Format, e.CoverUrl })
            .ToListAsync(ct);

        var flagged = new List<CoverEdition>();
        foreach (var e in editions)
        {
            if (string.IsNullOrWhiteSpace(e.CoverUrl))
            {
                flagged.Add(new CoverEdition(e.Id, e.Isbn, e.Format, e.CoverUrl, CoverTidyFlag.NoCover, 0));
                continue;
            }

            var others = await db.Books.AsNoTracking()
                .SelectMany(b => b.Editions)
                .Where(o => o.BookId != query.BookId && !o.IsUserSupplied && o.CoverUrl == e.CoverUrl)
                .Select(o => o.BookId)
                .Distinct()
                .CountAsync(ct);
            if (others > 0)
                flagged.Add(new CoverEdition(e.Id, e.Isbn, e.Format, e.CoverUrl, CoverTidyFlag.SharedUrl, others));
        }

        return new BookCoverEditions(query.BookId, book.Title, author ?? "", book.DefaultCoverArtUrl, flagged);
    }
}
