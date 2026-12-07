using BookTracker.Shared.Wishlist;

namespace BookTracker.Mobile.Cache.Presentation;

// Fetch-and-populate for the wishlist, shared by the catalog sync and the
// Wishlist tab's refresh button.
public static class WishlistRefresh
{
    /// <summary>Fetches the wishlist snapshot and replaces the cached wishlist
    /// (PopulateWishlistAsync also reconciles the Bought flags). Throws on failure.</summary>
    public static async Task RefreshAsync(
        Func<CancellationToken, Task<WishlistSnapshot>> fetch,
        ICatalogCache cache,
        CancellationToken ct = default)
    {
        var snapshot = await fetch(ct);
        await cache.PopulateWishlistAsync(snapshot);
    }

    /// <summary>Same as <see cref="RefreshAsync"/> but returns false instead of
    /// throwing, leaving the cached wishlist as it was.</summary>
    public static async Task<bool> TryRefreshAsync(
        Func<CancellationToken, Task<WishlistSnapshot>> fetch,
        ICatalogCache cache,
        CancellationToken ct = default)
    {
        try
        {
            await RefreshAsync(fetch, cache, ct);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
