using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>Soft-deletes a Book. The Book row survives as a tombstone
/// (DeletedAt stamped, hidden by the global query filter) so the catalog
/// snapshot can emit it in deletedIds[]; its Editions (and Copies via cascade)
/// are hard-removed, and its Tag joins cleared. Works are detached via the
/// ref-count lifecycle — a Work left in no other book is orphaned and deleted,
/// a Work still on another book survives detached.</summary>
public sealed record DeleteBook(int BookId) : ICommand;

public sealed class DeleteBookHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<DeleteBook>
{
    public async Task HandleAsync(DeleteBook command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var book = await BookDeletion.WithDeleteGraph(db.Books)
            .FirstOrDefaultAsync(b => b.Id == command.BookId, ct)
            ?? throw new NotFoundException($"Book {command.BookId} not found.");

        // Detaches Works (orphans removed, shared ones kept) and soft-deletes.
        BookDeletion.SoftDelete(db, book);

        await db.SaveChangesAsync(ct);
    }
}
