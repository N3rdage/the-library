using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>Flags the given books as suspected collections through the
/// entity's own rule (only a book with nothing said moves) and returns how many
/// moved. Ids with no book are ignored.</summary>
public sealed record FlagSuspectedCollections(IReadOnlyList<int> BookIds) : ICommand<int>;

public sealed class FlagSuspectedCollectionsHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<FlagSuspectedCollections, int>
{
    public async Task<int> HandleAsync(FlagSuspectedCollections command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var books = await db.Books.Where(b => command.BookIds.Contains(b.Id)).ToListAsync(ct);

        var moved = books.Count(book => book.FlagAsSuspectedCollection());

        await db.SaveChangesAsync(ct);
        return moved;
    }
}
