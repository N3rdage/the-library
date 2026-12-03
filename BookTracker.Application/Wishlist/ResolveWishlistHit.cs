using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Wishlist;

/// <summary>What <see cref="ResolveWishlistHit"/> found for an ISBN.</summary>
public enum WishlistHitOutcome
{
    /// <summary>No wishlist item carries the ISBN; nothing was removed.</summary>
    None,
    /// <summary>Exactly one item carries the ISBN and it was removed.</summary>
    Resolved,
    /// <summary>Several items carry the ISBN, so none was removed.</summary>
    Ambiguous,
}

/// <summary>The outcome of a wishlist ISBN match: <see cref="Title"/> is the removed
/// item's title when <see cref="Outcome"/> is Resolved, and <see cref="MatchCount"/>
/// is how many items carried the ISBN.</summary>
public sealed record WishlistHitResult(WishlistHitOutcome Outcome, string? Title, int MatchCount)
{
    public static readonly WishlistHitResult NoMatch = new(WishlistHitOutcome.None, null, 0);

    /// <summary>What to tell the user after a save, or null when nothing matched.
    /// One wording for the Add page and the API.</summary>
    public string? Message => Outcome switch
    {
        WishlistHitOutcome.Resolved => $"Removed \"{Title}\" from your wishlist: you now own it.",
        WishlistHitOutcome.Ambiguous => $"This ISBN matches {MatchCount} wishlist items, so none was removed. Check your wishlist.",
        _ => null,
    };
}

/// <summary>A wishlist item reduced to what ISBN matching needs: its legacy
/// <c>Isbn</c> column and its <c>WishlistItemIsbn</c> rows.</summary>
public sealed record WishlistIsbnCandidate(int Id, string Title, string? LegacyIsbn, IReadOnlyList<string> RowIsbns);

/// <summary>Removes the wishlist item whose ISBN is the one just saved on a book:
/// a book now in the library is no longer wanted. Matching is on the exact
/// normalised ISBN only (digits and X, no ISBN-10/13 conversion), never title or
/// author, over the union of each item's legacy column and ISBN rows. Exactly one
/// matching item is removed (its ISBN rows cascade); several matching items mean
/// none is removed, and the result says so. A blank ISBN matches nothing.</summary>
public sealed record ResolveWishlistHit(string? Isbn) : ICommand<WishlistHitResult>;

public sealed class ResolveWishlistHitHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<ResolveWishlistHit, WishlistHitResult>
{
    public async Task<WishlistHitResult> HandleAsync(ResolveWishlistHit command, CancellationToken ct = default)
    {
        if (NormaliseIsbn(command.Isbn).Length == 0) return WishlistHitResult.NoMatch;

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var candidates = await db.WishlistItems
            .AsNoTracking()
            .Select(w => new WishlistIsbnCandidate(
                w.Id, w.Title, w.Isbn, w.Isbns.Select(i => i.Isbn).ToList()))
            .ToListAsync(ct);

        var result = Match(command.Isbn, candidates, out var matchedId);
        if (result.Outcome != WishlistHitOutcome.Resolved) return result;

        var item = await db.WishlistItems.FindAsync([matchedId], ct);
        if (item is null) return WishlistHitResult.NoMatch; // gone since the read

        db.WishlistItems.Remove(item);
        await db.SaveChangesAsync(ct);
        return result;
    }

    /// <summary>Digits and X only, X upper-cased: the form both sides of a match are
    /// compared in. Empty when nothing is left.</summary>
    public static string NormaliseIsbn(string? isbn) =>
        string.IsNullOrEmpty(isbn)
            ? string.Empty
            : new string(isbn.Where(c => char.IsAsciiDigit(c) || c is 'x' or 'X')
                .Select(char.ToUpperInvariant).ToArray());

    /// <summary>Picks the wishlist item an ISBN resolves: the one item carrying it, or
    /// an ambiguous result when several do. <paramref name="matchedId"/> is the item
    /// to remove when the outcome is Resolved.</summary>
    public static WishlistHitResult Match(
        string? isbn, IEnumerable<WishlistIsbnCandidate> candidates, out int matchedId)
    {
        matchedId = 0;
        var wanted = NormaliseIsbn(isbn);
        if (wanted.Length == 0) return WishlistHitResult.NoMatch;

        var matches = candidates
            .Where(c => NormaliseIsbn(c.LegacyIsbn) == wanted || c.RowIsbns.Any(r => NormaliseIsbn(r) == wanted))
            .DistinctBy(c => c.Id)
            .ToList();

        switch (matches.Count)
        {
            case 0:
                return WishlistHitResult.NoMatch;
            case 1:
                matchedId = matches[0].Id;
                return new WishlistHitResult(WishlistHitOutcome.Resolved, matches[0].Title, 1);
            default:
                return new WishlistHitResult(WishlistHitOutcome.Ambiguous, null, matches.Count);
        }
    }
}
