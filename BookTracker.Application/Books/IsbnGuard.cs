using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>
/// Enforces the cross-row Edition invariant the aggregate can't see on its own:
/// <c>Edition.Isbn</c> is unique (a filtered unique index backs it), and the index
/// also covers editions of soft-deleted books, which the global Book query filter
/// hides. Turns the database's raw constraint violation into a user-safe
/// <see cref="DomainRuleException"/>, so a duplicate ISBN on create is a clean
/// message (a 409 over the API) instead of a 500. Same two layers as
/// <c>SeriesNameGuard</c>: a pre-check, and a save that re-checks after a
/// <see cref="DbUpdateException"/> to close the check-then-act race.
/// </summary>
internal static class IsbnGuard
{
    /// <summary>Pre-check: throws the friendly error if the ISBN is already taken.</summary>
    public static async Task EnsureUniqueAsync(BookTrackerDbContext db, string? isbn, CancellationToken ct)
    {
        var owner = await FindOwnerAsync(db, isbn, ct);
        if (owner is not null)
            throw Duplicate(owner);
    }

    /// <summary>Saves, translating a unique-index violation on the ISBN into the
    /// friendly <see cref="DomainRuleException"/>. Any other failure propagates
    /// unchanged.</summary>
    public static async Task SaveTranslatingDuplicateAsync(
        BookTrackerDbContext db, string? isbn, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (!ct.IsCancellationRequested)
        {
            var owner = await FindOwnerAsync(db, isbn, ct);
            if (owner is not null)
                throw Duplicate(owner);
            throw;
        }
    }

    private static async Task<IsbnOwner?> FindOwnerAsync(BookTrackerDbContext db, string? isbn, CancellationToken ct)
    {
        var trimmed = isbn?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;

        return await db.Editions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.Isbn == trimmed)
            .Select(e => new IsbnOwner(trimmed, e.Book.Title, e.Book.DeletedAt != null))
            .FirstOrDefaultAsync(ct);
    }

    private static DomainRuleException Duplicate(IsbnOwner owner) => owner.Deleted
        ? new DomainRuleException($"ISBN {owner.Isbn} belongs to a deleted book.")
        : new DomainRuleException($"“{owner.Title}” with ISBN {owner.Isbn} is already in the library.");

    private sealed record IsbnOwner(string Isbn, string Title, bool Deleted);
}
