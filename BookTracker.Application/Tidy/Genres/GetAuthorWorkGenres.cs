using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>Every work of a live book with each of its Author-role authors,
/// rolled up to the canonical author, and its genre ids, for the author-wide
/// sub-genre rule. A work with two authors appears once for each.</summary>
public sealed record GetAuthorWorkGenres : IQuery<IReadOnlyList<AuthorWorkRow>>;

public sealed class GetAuthorWorkGenresHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetAuthorWorkGenres, IReadOnlyList<AuthorWorkRow>>
{
    public async Task<IReadOnlyList<AuthorWorkRow>> HandleAsync(GetAuthorWorkGenres query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var books = await db.Books.AsNoTracking()
            .OrderBy(b => b.Id)
            .Select(b => new
            {
                b.Id,
                b.Title,
                Works = b.BookWorks
                    .Select(bw => new
                    {
                        bw.WorkId,
                        bw.Work.Title,
                        Authors = bw.Work.WorkAuthors
                            .Where(wa => wa.Role == AuthorRole.Author)
                            .Select(wa => new
                            {
                                Id = wa.Author.CanonicalAuthorId ?? wa.AuthorId,
                                Name = wa.Author.CanonicalAuthor == null ? wa.Author.Name : wa.Author.CanonicalAuthor.Name,
                            })
                            .ToList(),
                        GenreIds = bw.Work.Genres.Select(g => g.Id).ToList(),
                    })
                    .ToList(),
            })
            .ToListAsync(ct);

        return books
            .SelectMany(b => b.Works.SelectMany(w => w.Authors.Select(a => new AuthorWorkRow(
                b.Id, b.Title, b.Works.Count, w.WorkId, w.Title, a.Id, a.Name, w.GenreIds.Order().ToList()))))
            .ToList();
    }
}
