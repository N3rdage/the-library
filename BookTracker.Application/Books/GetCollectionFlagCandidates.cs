using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>The next page of books the AI is asked about as probable
/// collections, by id after <see cref="AfterId"/>: in the collection, nothing
/// said about their collection state yet, one work, not a reference book, not
/// an encyclopaedia and not a comic or graphic-novel volume (a work with an
/// illustrator credit, which is how the set import records those).</summary>
public sealed record GetCollectionFlagCandidates(int? AfterId, int Limit) : IQuery<CollectionFlagCandidates>
{
    /// <summary>The genre whose books are never asked about.</summary>
    public const string EncyclopediasGenre = "Encyclopedias";
}

/// <summary>A page of candidates and whether any candidate follows the last one.</summary>
public sealed record CollectionFlagCandidates(IReadOnlyList<CollectionFlagBook> Books, bool HasMore);

/// <summary>What the AI is told about one candidate: its work's title, subtitle,
/// lead authors (comma-joined), first-published year, and the book's series.</summary>
public sealed record CollectionFlagBook(
    int Id, string Title, string? Subtitle, string Author, int? FirstPublishedYear, string? SeriesName);

public sealed class GetCollectionFlagCandidatesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetCollectionFlagCandidates, CollectionFlagCandidates>
{
    public async Task<CollectionFlagCandidates> HandleAsync(GetCollectionFlagCandidates query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var candidates = db.Books
            .AsNoTracking()
            .InCollection()
            .Where(b => b.CollectionState == BookCollectionState.NothingSaid
                && b.Status != BookStatus.Reference
                && b.Works.Count == 1
                && !b.Works.Any(w => w.Genres.Any(g => g.Name == GetCollectionFlagCandidates.EncyclopediasGenre))
                && !b.Works.Any(w => w.WorkAuthors.Any(wa => wa.Role == AuthorRole.Illustrator)));
        if (query.AfterId is { } afterId) candidates = candidates.Where(b => b.Id > afterId);

        var raw = await candidates
            .OrderBy(b => b.Id)
            .Take(query.Limit)
            .Select(b => new
            {
                b.Id,
                WorkTitle = b.Works.Select(w => w.Title).First(),
                Subtitle = b.Works.Select(w => w.Subtitle).First(),
                Authors = b.Works.SelectMany(w => w.WorkAuthors)
                    .Where(wa => wa.Role == AuthorRole.Author)
                    .OrderBy(wa => wa.Order)
                    .Select(wa => wa.Author.Name)
                    .ToList(),
                FirstPublished = b.Works.Select(w => w.FirstPublishedDate).First(),
                SeriesName = b.Series == null ? null : b.Series.Name,
            })
            .ToListAsync(ct);

        var books = raw.Select(r => new CollectionFlagBook(
            r.Id, r.WorkTitle, r.Subtitle, string.Join(", ", r.Authors), r.FirstPublished?.Year, r.SeriesName)).ToList();

        var lastId = books.Count > 0 ? books[^1].Id : 0;
        var hasMore = books.Count > 0
            && await candidates.AnyAsync(b => b.Id > lastId, ct);
        return new CollectionFlagCandidates(books, hasMore);
    }
}
