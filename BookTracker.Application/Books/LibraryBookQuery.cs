using BookTracker.Data;
using BookTracker.Data.Models;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

// Shared filtered Book query for the Library read models — just the filter
// predicate, so the flat-list (GetLibraryBooks) and grouped (GetLibraryGroups)
// reads filter identically. The filters are all `.Any()` → SQL `EXISTS`, so no
// Includes are needed: GetLibraryGroups projects via SelectMany/GroupBy and
// GetLibraryBooks projects its page (both close-2b), so the old 4-collection
// Include cartesian (TD-2) is gone.
internal static class LibraryBookQuery
{
    // The one rule for "various authors": two of the book's works have different
    // lead authors, the lead being a work's lowest-Order Author-role credit rolled
    // up to the canonical (a pen name counts as its canonical). Order runs per
    // role, so translators, editors and the other roles are left out. Works
    // without an Author-role credit are ignored, so a single work with co-authors,
    // or an omnibus of one author's works, is not various. The filter below, the
    // author grouping and the list's author line all use it.
    public static readonly Expression<Func<Book, bool>> HasVariousAuthors = b =>
        b.Works.Any(w1 => w1.WorkAuthors.Any(x => x.Role == AuthorRole.Author) && b.Works.Any(w2 =>
            w2.WorkAuthors.Any(x => x.Role == AuthorRole.Author) &&
            w1.WorkAuthors.Where(x => x.Role == AuthorRole.Author).OrderBy(x => x.Order)
                .Select(x => x.Author.CanonicalAuthorId ?? x.AuthorId).First() !=
            w2.WorkAuthors.Where(x => x.Role == AuthorRole.Author).OrderBy(x => x.Order)
                .Select(x => x.Author.CanonicalAuthorId ?? x.AuthorId).First()));

    // The negation of HasVariousAuthors, built from it so the two cannot drift.
    public static readonly Expression<Func<Book, bool>> LacksVariousAuthors =
        Expression.Lambda<Func<Book, bool>>(Expression.Not(HasVariousAuthors.Body), HasVariousAuthors.Parameters);

    public static IQueryable<Book> Filtered(BookTrackerDbContext db, LibraryFilter f)
    {
        IQueryable<Book> query = db.Books.AsNoTracking();

        query = f.ShowRemoved ? query.Removed() : query.InCollection();

        if (!string.IsNullOrWhiteSpace(f.SearchTerm))
        {
            var term = f.SearchTerm.Trim();
            query = query.Where(b =>
                b.Title.Contains(term) ||
                b.Works.Any(w => w.Title.Contains(term) || w.Authors.Any(a => a.Name.Contains(term))));
        }

        if (!string.IsNullOrEmpty(f.Category) && Enum.TryParse<BookCategory>(f.Category, out var cat))
        {
            query = query.Where(b => b.Category == cat);
        }

        if (f.GenreId > 0)
            query = query.Where(b => b.Works.Any(w => w.Genres.Any(g => g.Id == f.GenreId)));
        else if (f.GenreId == -1)
            query = query.Where(b => !b.Works.Any(w => w.Genres.Any()));

        if (f.SeriesId > 0)
            query = query.Where(b => b.SeriesId == f.SeriesId);
        else if (f.SeriesId == -1)
            query = query.Where(b => b.SeriesId == null);

        if (f.TagId > 0)
            query = query.Where(b => b.Tags.Any(t => t.Id == f.TagId));

        if (f.Status.HasValue)
            query = query.Where(b => b.Status == f.Status.Value);

        if (!string.IsNullOrWhiteSpace(f.Author))
        {
            var author = f.Author.Trim();
            query = query.Where(b => b.Works.Any(w =>
                w.Authors.Any(a =>
                    a.Name == author ||
                    (a.CanonicalAuthor != null && a.CanonicalAuthor.Name == author))));
        }

        if (f.VariousAuthors)
            query = query.Where(HasVariousAuthors);

        return query;
    }
}
