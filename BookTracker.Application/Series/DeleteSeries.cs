using BookTracker.Application.Books;
using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Series;

/// <summary>Hard-deletes a Series. Each member Book is loaded and cleared through
/// <c>Book.ClearSeries()</c> (nulling <c>SeriesId</c>, <c>SeriesOrder</c> and
/// <c>SeriesOrderDisplay</c>) in the same save as the removal, so by default the
/// Books survive outside any series and <c>BookUpdatedAtInterceptor</c> bumps their
/// <c>UpdatedAt</c> for the Bookshelf delta sync. With <c>DeleteBooks</c> every
/// member Book is also soft-deleted as <c>DeleteBook</c> does (tombstone, Editions
/// and Copies removed, orphaned Works removed) in that same save; if any member has
/// a copy lent out the whole delete is refused with a <c>DomainRuleException</c>
/// naming those books, and nothing changes. WishlistItems that referenced the
/// Series are detached by the database's <c>ON DELETE SET NULL</c>. Idempotent: a
/// no-op if the Series is already gone.</summary>
public sealed record DeleteSeries(int SeriesId, bool DeleteBooks = false) : ICommand;

public sealed class DeleteSeriesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<DeleteSeries>
{
    public async Task HandleAsync(DeleteSeries command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var series = await db.Series.FindAsync([command.SeriesId], ct);
        if (series is null) return; // already deleted — idempotent

        var source = command.DeleteBooks ? BookDeletion.WithDeleteGraph(db.Books) : db.Books;
        var members = await source
            .Where(b => b.SeriesId == command.SeriesId)
            .ToListAsync(ct);

        if (command.DeleteBooks)
        {
            var lent = members
                .Where(b => b.Editions.Any(e => e.Copies.Any(c => c.OpenLoan is not null)))
                .Select(b => b.Title)
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (lent.Count > 0)
                throw new DomainRuleException(
                    $"These books have a copy lent out: {string.Join(", ", lent)}. Return the loans first, or keep the books.");
        }

        foreach (var book in members)
        {
            book.ClearSeries();
            if (command.DeleteBooks) BookDeletion.SoftDelete(db, book);
        }

        db.Series.Remove(series);
        await db.SaveChangesAsync(ct);
    }
}
