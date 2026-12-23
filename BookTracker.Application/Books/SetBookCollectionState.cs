using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>Records Drew's answer to "is this book a collection": NotVerified,
/// Verified or NotACollection, from any state. Throws
/// <see cref="NotFoundException"/> when the book is gone, and the entity's
/// DomainRuleException for any other state (NothingSaid, Suspected, undefined).</summary>
public sealed record SetBookCollectionState(int BookId, BookCollectionState State) : ICommand;

public sealed class SetBookCollectionStateHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<SetBookCollectionState>
{
    public async Task HandleAsync(SetBookCollectionState command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var book = await db.Books.FindAsync([command.BookId], ct)
            ?? throw new NotFoundException($"Book {command.BookId} not found.");
        book.SetCollectionState(command.State);
        await db.SaveChangesAsync(ct);
    }
}
