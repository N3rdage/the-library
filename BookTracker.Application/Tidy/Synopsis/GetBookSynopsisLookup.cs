using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>One book as the synopsis-lookup tidy-up examines it: its title,
/// its works' ids and synopsis state, and its editions' ISBNs by edition id.
/// Null when the book is gone.</summary>
public sealed record GetBookSynopsisLookup(int BookId) : IQuery<BookSynopsisLookup?>;

public sealed record BookSynopsisLookupWork(int WorkId, string Title, bool HasSynopsis);

public sealed record BookSynopsisLookup(
    int BookId, string Title, IReadOnlyList<BookSynopsisLookupWork> Works, IReadOnlyList<string> Isbns);

public sealed class GetBookSynopsisLookupHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookSynopsisLookup, BookSynopsisLookup?>
{
    public async Task<BookSynopsisLookup?> HandleAsync(GetBookSynopsisLookup query, CancellationToken ct = default)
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
            .Select(bw => new BookSynopsisLookupWork(bw.WorkId, bw.Work.Title, bw.Work.Synopsis != null))
            .ToListAsync(ct);

        var isbns = await db.Books.AsNoTracking()
            .Where(b => b.Id == query.BookId)
            .SelectMany(b => b.Editions)
            .Where(e => e.Isbn != null && e.Isbn != "")
            .OrderBy(e => e.Id)
            .Select(e => e.Isbn!)
            .ToListAsync(ct);

        return new BookSynopsisLookup(query.BookId, title, works, isbns);
    }
}
