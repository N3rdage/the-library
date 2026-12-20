using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>The per-book soft-delete shared by <see cref="DeleteBook"/> and the
/// delete-with-books mode of <c>DeleteSeries</c>: what to load, and what to do
/// with it, before one <c>SaveChangesAsync</c>.</summary>
internal static class BookDeletion
{
    /// <summary>The graph a delete needs: Copies and their Loans (so SoftDelete can
    /// refuse while a copy is lent out), each Edition's Images (the image→copy
    /// foreign key has no database action, so EF must see the images to delete
    /// them with the edition before it deletes the copies), Tags, and BookWorks
    /// with each Work's own BookWorks so RemoveFrom can ref-count it across its
    /// other books.</summary>
    public static IQueryable<Book> WithDeleteGraph(IQueryable<Book> books) => books
        .Include(b => b.Editions).ThenInclude(e => e.Copies).ThenInclude(c => c.Loans)
        .Include(b => b.Editions).ThenInclude(e => e.Images)
        .Include(b => b.Tags)
        .Include(b => b.BookWorks).ThenInclude(bw => bw.Work).ThenInclude(w => w.BookWorks);

    /// <summary>Detaches the book's Works (a Work left in no book is orphaned and
    /// removed, one still on another book survives) and soft-deletes the book.
    /// Does not save.</summary>
    public static void SoftDelete(BookTrackerDbContext db, Book book)
    {
        var orphaned = new List<Work>();
        foreach (var work in book.BookWorks.Select(bw => bw.Work).ToList())
            if (work.RemoveFrom(book)) orphaned.Add(work);
        if (orphaned.Count > 0) db.Works.RemoveRange(orphaned);

        // SoftDelete() orphan-removes the Editions (Copies cascade), clears the
        // Tag joins, and stamps the tombstone.
        book.SoftDelete();
    }
}
