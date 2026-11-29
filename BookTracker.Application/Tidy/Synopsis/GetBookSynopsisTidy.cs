using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Synopsis;

/// <summary>One book as the synopsis tidy-up examines it: its title and lead
/// author, and, in the book's work order, its works whose synopsis is from a
/// catalogue, that have no waiting or rejected synopsis-tidy proposal, and whose lowest live book id is this book's (see
/// <see cref="GetSynopsisTidyCandidates"/>). Null when the book is gone.</summary>
public sealed record GetBookSynopsisTidy(int BookId) : IQuery<BookSynopsisTidy?>;

public sealed record BookSynopsisTidyWork(int WorkId, string Title, string? Author, string Synopsis, SynopsisSource Source);

public sealed record BookSynopsisTidy(int BookId, string Title, IReadOnlyList<BookSynopsisTidyWork> Works);

public sealed class GetBookSynopsisTidyHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookSynopsisTidy, BookSynopsisTidy?>
{
    public async Task<BookSynopsisTidy?> HandleAsync(GetBookSynopsisTidy query, CancellationToken ct = default)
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
            .Where(bw => bw.Work.Synopsis != null
                && (bw.Work.SynopsisSource == SynopsisSource.OpenLibrary
                    || bw.Work.SynopsisSource == SynopsisSource.GoogleBooks
                    || bw.Work.SynopsisSource == SynopsisSource.Trove))
            .Where(bw => !db.TidyProposals.Any(p => p.Kind == TidyProposalKind.WorkSynopsisTidy
                && p.SubjectKey == "work:" + bw.WorkId
                && (p.State == TidyProposalState.Waiting || p.State == TidyProposalState.Rejected)))
            .OrderBy(bw => bw.Order).ThenBy(bw => bw.WorkId)
            .Select(bw => new BookSynopsisTidyWork(
                bw.WorkId,
                bw.Work.Title,
                bw.Work.WorkAuthors
                    .Where(wa => wa.Role == AuthorRole.Author)
                    .OrderBy(wa => wa.Order)
                    .Select(wa => wa.Author.Name)
                    .FirstOrDefault(),
                bw.Work.Synopsis!,
                bw.Work.SynopsisSource))
            .ToListAsync(ct);
        if (works.Count == 0) return new BookSynopsisTidy(query.BookId, title, []);

        // The lowest live book each work is in, read through db.Books so the
        // soft-delete filter applies.
        var workIds = works.Select(w => w.WorkId).ToList();
        var firstBooks = await db.Books.AsNoTracking()
            .SelectMany(b => b.BookWorks)
            .Where(bw => workIds.Contains(bw.WorkId))
            .GroupBy(bw => bw.WorkId)
            .Select(g => new { WorkId = g.Key, FirstBookId = g.Min(bw => bw.BookId) })
            .ToDictionaryAsync(x => x.WorkId, x => x.FirstBookId, ct);

        return new BookSynopsisTidy(
            query.BookId, title,
            works.Where(w => firstBooks.GetValueOrDefault(w.WorkId) == query.BookId).ToList());
    }
}
