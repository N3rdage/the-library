using BookTracker.Mobile.Cache.Presentation;
using BookTracker.Shared.Wishlist;

namespace BookTracker.Mobile.Cache.Tests;

[Trait("Category", "Unit")]
public class WishlistRefreshTests
{
    private static async Task<CatalogCache> NewCacheAsync()
    {
        var cache = new CatalogCache();
        var path = Path.Combine(Path.GetTempPath(), $"booktracker-wishlistrefresh-test-{Guid.NewGuid():N}.db");
        await cache.InitAsync(path);
        return cache;
    }

    private static WishlistSnapshot Snapshot(params WishlistItemSnapshot[] items) =>
        new("test-v1", new DateTime(2026, 5, 25, 12, 0, 0, DateTimeKind.Utc), items);

    private static WishlistItemSnapshot Item(int id, string title) =>
        new(id, title, "Author", "Medium",
            Isbn: null, SeriesId: null, SeriesOrder: null,
            DateAdded: new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            CoverUrl: null, Isbns: null);

    [Fact]
    public async Task TryRefreshAsync_PopulatesCacheFromFetchAndReturnsNoFailure()
    {
        var cache = await NewCacheAsync();

        var failure = await WishlistRefresh.TryRefreshAsync(
            _ => Task.FromResult(Snapshot(Item(1, "Foundation"), Item(2, "Dune"))), cache);

        Assert.Null(failure);
        var items = await cache.GetWishlistAsync();
        Assert.Equal(new[] { "Dune", "Foundation" }, items.Select(i => i.Title).Order().ToArray());
        Assert.Equal("Synced ✓ (delta · no changes)",
            SyncStatusLine.Compose("delta · no changes", serverLacksSeries: false, wishlistFailure: failure));
    }

    [Fact]
    public async Task TryRefreshAsync_FetchThrows_ReturnsFailureAndKeepsCachedWishlist()
    {
        var cache = await NewCacheAsync();
        await cache.PopulateWishlistAsync(Snapshot(Item(1, "Foundation")));

        var failure = await WishlistRefresh.TryRefreshAsync(
            _ => throw new HttpRequestException("offline"), cache);

        Assert.Equal("HttpRequestException", failure);
        var items = await cache.GetWishlistAsync();
        Assert.Equal("Foundation", Assert.Single(items).Title);
        Assert.Equal("Synced ✓ (delta · no changes) · wishlist not refreshed (HttpRequestException)",
            SyncStatusLine.Compose("delta · no changes", serverLacksSeries: false, wishlistFailure: failure));
    }

    [Fact]
    public async Task RefreshAsync_FetchThrows_Propagates()
    {
        var cache = await NewCacheAsync();

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            WishlistRefresh.RefreshAsync(_ => throw new HttpRequestException("offline"), cache));
    }

    [Theory]
    [InlineData(false, null, "Synced ✓ (full)")]
    [InlineData(true, null, "Synced ✓ (full, server lacks /series field — redeploy Web)")]
    [InlineData(true, "TaskCanceledException", "Synced ✓ (full, server lacks /series field — redeploy Web) · wishlist not refreshed (TaskCanceledException)")]
    public void Compose_CombinesSeriesNoteAndWishlistSuffix(bool lacksSeries, string? wishlistFailure, string expected) =>
        Assert.Equal(expected, SyncStatusLine.Compose("full", lacksSeries, wishlistFailure));
}
