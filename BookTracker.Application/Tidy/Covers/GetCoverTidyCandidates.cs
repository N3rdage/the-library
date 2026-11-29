using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Covers;

/// <summary>The books the cover tidy-up looks at, by id ascending: a live book
/// with at least one edition that is not user-supplied and either has no cover
/// or has a cover URL that an edition of a different live book also has, not
/// as a photo of the user's own. Editions of a soft-deleted book are neither flagged nor counted
/// towards sharing.</summary>
public sealed record GetCoverTidyCandidates : IQuery<IReadOnlyList<int>>;

public sealed class GetCoverTidyCandidatesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetCoverTidyCandidates, IReadOnlyList<int>>
{
    public async Task<IReadOnlyList<int>> HandleAsync(GetCoverTidyCandidates query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        return await db.Books.AsNoTracking()
            .SelectMany(b => b.Editions)
            .Where(e => !e.IsUserSupplied
                && (string.IsNullOrWhiteSpace(e.CoverUrl)
                    || db.Books.SelectMany(o => o.Editions)
                        .Any(o => o.BookId != e.BookId && !o.IsUserSupplied && o.CoverUrl == e.CoverUrl)))
            .Select(e => e.BookId)
            .Distinct()
            .OrderBy(id => id)
            .ToListAsync(ct);
    }
}
