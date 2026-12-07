namespace BookTracker.Mobile.Cache.Presentation;

// Status line shown after a successful catalog sync.
public static class SyncStatusLine
{
    /// <summary>"Synced ✓ (delta · no changes)", with the missing-/series note
    /// and a "wishlist not refreshed (failure)" suffix when they apply.</summary>
    public static string Compose(string detail, bool serverLacksSeries, string? wishlistFailure)
    {
        var line = serverLacksSeries
            ? $"Synced ✓ ({detail}, server lacks /series field — redeploy Web)"
            : $"Synced ✓ ({detail})";
        return wishlistFailure is null ? line : $"{line} · wishlist not refreshed ({wishlistFailure})";
    }
}
