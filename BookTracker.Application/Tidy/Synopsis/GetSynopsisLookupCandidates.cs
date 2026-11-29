using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>The books the synopsis-lookup tidy-up looks at, by id ascending:
/// live books with exactly one work, that work having no synopsis, and at
/// least one edition with an ISBN. A book of several works is out of scope,
/// since a catalogue's description for an ISBN describes the whole
/// collection, not one of its works; a book with no ISBN is skipped, since a
/// title search could match the wrong book.</summary>
public sealed record GetSynopsisLookupCandidates : IQuery<IReadOnlyList<int>>;

public sealed class GetSynopsisLookupCandidatesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetSynopsisLookupCandidates, IReadOnlyList<int>>
{
    public async Task<IReadOnlyList<int>> HandleAsync(GetSynopsisLookupCandidates query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        return await db.Books.AsNoTracking()
            .Where(b => b.BookWorks.Count == 1
                && b.BookWorks.All(bw => bw.Work.Synopsis == null)
                && b.Editions.Any(e => e.Isbn != null && e.Isbn != ""))
            .OrderBy(b => b.Id)
            .Select(b => b.Id)
            .ToListAsync(ct);
    }
}
