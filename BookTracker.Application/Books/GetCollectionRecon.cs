using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>The collection recon list: books that are, or may be, collections
/// and wait for Drew's answer (Suspected or NotVerified), by title. A given
/// <see cref="State"/> narrows the rows to that one of the two; the counts
/// always cover both, whatever the filter. Books removed from the collection
/// (they have copies and none is owned) are left out of rows and counts. Throws ArgumentOutOfRangeException
/// for a filter outside the two.</summary>
public sealed record GetCollectionRecon(BookCollectionState? State = null) : IQuery<CollectionReconResult>
{
    /// <summary>The states the recon list shows.</summary>
    public static bool IsReconState(BookCollectionState state) =>
        state is BookCollectionState.Suspected or BookCollectionState.NotVerified;
}

public sealed record CollectionReconResult(
    IReadOnlyList<CollectionReconRow> Books, int SuspectedCount, int NotVerifiedCount);

/// <summary>One book on the recon list. AuthorName is the library list's author
/// line: the distinct lead authors comma-joined, or "Various authors (N)" when
/// the works have different lead authors.</summary>
public sealed record CollectionReconRow(
    int Id, string Title, string AuthorName, string? CoverUrl, int WorkCount, BookCollectionState State);

public sealed class GetCollectionReconHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetCollectionRecon, CollectionReconResult>
{
    public async Task<CollectionReconResult> HandleAsync(GetCollectionRecon query, CancellationToken ct = default)
    {
        if (query.State is { } filter && !GetCollectionRecon.IsReconState(filter))
            throw new ArgumentOutOfRangeException(nameof(query), filter, "The recon list holds only Suspected and NotVerified books.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var counts = await db.Books
            .AsNoTracking()
            .InCollection()
            .Where(b => b.CollectionState == BookCollectionState.Suspected
                || b.CollectionState == BookCollectionState.NotVerified)
            .GroupBy(b => b.CollectionState)
            .Select(g => new { State = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        IQueryable<Book> books = db.Books.AsNoTracking().InCollection();
        books = query.State is { } state
            ? books.Where(b => b.CollectionState == state)
            : books.Where(b => b.CollectionState == BookCollectionState.Suspected
                || b.CollectionState == BookCollectionState.NotVerified);

        var raw = await books
            .OrderBy(b => b.Title)
            .ThenBy(b => b.Id)
            .Select(b => new
            {
                b.Id,
                b.Title,
                b.DefaultCoverArtUrl,
                b.CollectionState,
                WorkCount = b.Works.Count,
                Authors = b.Works.Select(w => w.WorkAuthors
                    .Where(wa => wa.Role == AuthorRole.Author)
                    .OrderBy(wa => wa.Order)
                    .Select(wa => wa.Author.Name)
                    .ToList()).ToList(),
            })
            .ToListAsync(ct);

        var ids = raw.Select(b => b.Id).ToList();
        var variousIds = (await db.Books.AsNoTracking()
            .Where(b => ids.Contains(b.Id))
            .Where(LibraryBookQuery.HasVariousAuthors)
            .Select(b => b.Id)
            .ToListAsync(ct)).ToHashSet();

        var rows = raw.Select(b => new CollectionReconRow(
            b.Id,
            b.Title,
            GetLibraryBooksHandler.AuthorLine(b.Authors.SelectMany(a => a).Distinct().ToList(), variousIds.Contains(b.Id)),
            b.DefaultCoverArtUrl,
            b.WorkCount,
            b.CollectionState)).ToList();

        return new CollectionReconResult(
            rows,
            counts.FirstOrDefault(c => c.State == BookCollectionState.Suspected)?.Count ?? 0,
            counts.FirstOrDefault(c => c.State == BookCollectionState.NotVerified)?.Count ?? 0);
    }
}
