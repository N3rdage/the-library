using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Covers;

/// <summary>The books the cover tidy-up looks at, by id ascending: every live
/// book with at least one edition that is not user-supplied, whether or not it
/// has a cover. A soft-deleted book is left out.</summary>
public sealed record GetCoverTidyCandidates : IQuery<IReadOnlyList<int>>;

public sealed class GetCoverTidyCandidatesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetCoverTidyCandidates, IReadOnlyList<int>>
{
    public async Task<IReadOnlyList<int>> HandleAsync(GetCoverTidyCandidates query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        return await db.Books.AsNoTracking()
            .SelectMany(b => b.Editions)
            .Where(e => !e.IsUserSupplied)
            .Select(e => e.BookId)
            .Distinct()
            .OrderBy(id => id)
            .ToListAsync(ct);
    }
}
