using BookTracker.Mobile.Cache;

namespace BookTracker.Mobile.Theming;

/// <summary>
/// Shared async cover loader for book rows: fetches + disk-caches the cover via
/// the catalog cache (<see cref="ICatalogCache.EnsureCoverCachedAsync"/>), then
/// swaps the placeholder glyph for the image on the UI thread. Best-effort — on
/// failure the placeholder stays and the next render of the row retries.
/// </summary>
public static class Covers
{
    /// <summary>Streams the bytes at <paramref name="coverUrl"/> (not disk-cached)
    /// into the slot; best-effort, the placeholder stays on any failure. Only an
    /// absolute https URL is fetched, and only an image whose header declares no
    /// more than <see cref="CoverImageGuard.MaxSourcePixels"/> is shown, the same
    /// checks the catalog cover cache makes.</summary>
    public static async Task LoadUrlIntoAsync(
        IHttpClientFactory httpFactory,
        string? coverUrl,
        Image target,
        Label placeholder)
    {
        if (!CoverImageGuard.IsAllowedUrl(coverUrl)) return;
        try
        {
            var http = httpFactory.CreateClient("covers");
            var bytes = await http.GetByteArrayAsync(coverUrl);
            if (!CoverImageGuard.IsDecodableWithinPixelCap(bytes)) return;
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                target.Source = ImageSource.FromStream(() => new MemoryStream(bytes));
                return target.CrossFadeAsync(placeholder);
            });
        }
        catch
        {
            // Placeholder stays.
        }
    }

    public static async Task LoadIntoAsync(
        ICatalogCache cache,
        IHttpClientFactory httpFactory,
        int bookId,
        Image target,
        Label placeholder)
    {
        try
        {
            var http = httpFactory.CreateClient("covers");
            var path = await cache.EnsureCoverCachedAsync(bookId, http);
            if (path is null) return;
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                target.Source = ImageSource.FromFile(path);
                return target.CrossFadeAsync(placeholder);
            });
        }
        catch
        {
            // Placeholder stays; a later render (revisit/scroll) retries.
        }
    }
}
