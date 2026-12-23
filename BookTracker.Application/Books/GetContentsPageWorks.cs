using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>The book's works and the rest of the library's, for comparing a contents page.</summary>
public sealed record ContentsPageWorks(IReadOnlyList<ComparisonWork> BookWorks, IReadOnlyList<ComparisonWork> LibraryWorks);

// Null when the book does not exist. The library list leaves out the book's own works.
public sealed record GetContentsPageWorks(int BookId) : IQuery<ContentsPageWorks?>;

public sealed class GetContentsPageWorksHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetContentsPageWorks, ContentsPageWorks?>
{
    public async Task<ContentsPageWorks?> HandleAsync(GetContentsPageWorks query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        if (!await db.Books.AsNoTracking().AnyAsync(b => b.Id == query.BookId, ct))
            return null;

        var works = await db.Works.AsNoTracking()
            .Select(w => new
            {
                w.Id,
                w.Title,
                Author = w.WorkAuthors.Where(wa => wa.Role == AuthorRole.Author).OrderBy(wa => wa.Order).Select(wa => wa.Author.Name).FirstOrDefault(),
                OrderOnBook = w.BookWorks.Where(bw => bw.BookId == query.BookId).Select(bw => (int?)bw.Order).FirstOrDefault()
            })
            .ToListAsync(ct);

        return new ContentsPageWorks(
            [.. works.Where(w => w.OrderOnBook is not null).OrderBy(w => w.OrderOnBook).ThenBy(w => w.Id)
                .Select(w => new ComparisonWork(w.Id, w.Title, w.Author))],
            [.. works.Where(w => w.OrderOnBook is null).Select(w => new ComparisonWork(w.Id, w.Title, w.Author))]);
    }
}
