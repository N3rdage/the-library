using BookTracker.Mobile.Cache;
using BookTracker.Mobile.Cache.Presentation;
using Microsoft.Maui.Networking;
using Microsoft.Maui.Storage;

namespace BookTracker.Mobile.Services;

/// <summary>
/// Owns the app's auth + catalog-sync state and operations, lifted out of
/// MainPage so the status sheet, the ambient SyncChip, and auto-sync-on-launch
/// all share one source of truth. Singleton — one sync state per app process.
/// Raises <see cref="StateChanged"/> whenever sign-in, connectivity, or cache
/// meta changes so headers/sheets can re-render.
/// </summary>
public interface ISyncService
{
    /// <summary>Last-known cache metadata (book/author counts, last-synced,
    /// watermark). Null until <see cref="RefreshMetaAsync"/> runs / no cache.</summary>
    CacheMeta? Meta { get; }
    bool IsSignedIn { get; }
    bool IsOnline { get; }
    /// <summary>True while <see cref="SyncCatalogAsync"/> holds the sync gate.</summary>
    bool IsSyncing { get; }
    /// <summary>Description of the last failed <see cref="SyncCatalogAsync"/>;
    /// null after a successful sync (or none yet).</summary>
    string? LastSyncError { get; }
    DateTime? LastSyncErrorAt { get; }
    event EventHandler? StateChanged;

    /// <summary>Opens the SQLite cache. Idempotent — safe to call repeatedly.</summary>
    Task InitAsync();
    Task<bool> RefreshSignInAsync();
    Task SignInAsync();
    Task SignOutAsync();
    /// <summary>Runs the catalog delta-sync (full / delta / version-changed
    /// decision tree) and refreshes <see cref="Meta"/>. Returns a status line.</summary>
    Task<string> SyncCatalogAsync();
    Task RefreshMetaAsync();
    /// <summary>Wipes the local cache (catalog, wishlist, covers, watermark) and
    /// refreshes <see cref="Meta"/> so the next sync is a full load. Stays signed
    /// in. Returns a status line; backs off while a sync is running.</summary>
    Task<string> ResetCacheAsync();
}

public sealed class SyncService : ISyncService
{
    private readonly IAuthService _auth;
    private readonly IApiClient _api;
    private readonly ICatalogCache _cache;
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private bool _initialised;

    public SyncService(IAuthService auth, IApiClient api, ICatalogCache cache)
    {
        _auth = auth;
        _api = api;
        _cache = cache;
        IsOnline = Connectivity.Current.NetworkAccess == NetworkAccess.Internet;
        Connectivity.Current.ConnectivityChanged += OnConnectivityChanged;
    }

    public CacheMeta? Meta { get; private set; }
    public bool IsSignedIn { get; private set; }
    public bool IsOnline { get; private set; }
    public bool IsSyncing { get; private set; }
    public string? LastSyncError { get; private set; }
    public DateTime? LastSyncErrorAt { get; private set; }
    public event EventHandler? StateChanged;

    private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
    {
        IsOnline = e.NetworkAccess == NetworkAccess.Internet;
        Raise();
    }

    public async Task InitAsync()
    {
        if (_initialised) return;
        var dbPath = Path.Combine(FileSystem.AppDataDirectory, "catalog.db");
        await _cache.InitAsync(dbPath);
        _initialised = true;
    }

    public async Task<bool> RefreshSignInAsync()
    {
        IsSignedIn = await _auth.IsSignedInAsync();
        Raise();
        return IsSignedIn;
    }

    public async Task SignInAsync()
    {
        await _auth.SignInAsync();
        IsSignedIn = true;
        Raise();
    }

    public async Task SignOutAsync()
    {
        await _auth.SignOutAsync();
        IsSignedIn = false;
        // Cache data is intentionally NOT wiped — it outlives sign-out so the
        // offline surfaces keep working.
        Raise();
    }

    public async Task RefreshMetaAsync()
    {
        try { Meta = await _cache.GetMetaAsync(); }
        catch { Meta = null; } // corrupt / un-init'd cache — render as "no cache".
        Raise();
    }

    public async Task<string> ResetCacheAsync()
    {
        // Same gate as sync: never wipe under a running Populate/ApplyDelta.
        if (!await _syncGate.WaitAsync(0))
            return "Sync already in progress…";
        try
        {
            await _cache.WipeAsync();
            // The delta-vs-full decision reads the in-memory Meta, not the DB,
            // so it must be reloaded (now null) or the next sync would still
            // send the old watermark against an empty cache.
            await RefreshMetaAsync();
            return "Local cache reset. Tap Refresh now to download the full catalogue.";
        }
        finally
        {
            _syncGate.Release();
        }
    }

    public async Task<string> SyncCatalogAsync()
    {
        // One sync at a time — launch auto-sync (AppShell) and a manual Refresh
        // (status sheet) must not both write the cache concurrently. A second
        // caller backs off rather than interleaving PopulateAsync/ApplyDeltaAsync.
        if (!await _syncGate.WaitAsync(0))
            return "Sync already in progress…";
        IsSyncing = true;
        Raise();
        try
        {
            // Delta-sync decision tree (lifted verbatim from the old
            // MainPage.OnLoadCatalogClicked):
            //   1. No watermark → first load → full PopulateAsync.
            //   2. Have watermark → GET ?since=<token>.
            //      a. Version matches → merge deltas via ApplyDeltaAsync.
            //      b. Version differs → server deploy invalidated cache shape;
            //         re-fetch WITHOUT the token for a true full snapshot before
            //         wiping (else a delta-window populate drops everything older).
            var storedToken = Meta?.LatestUpdatedAt;
            var storedVersion = Meta?.Version;
            var snapshot = await _api.GetCatalogSnapshotAsync(since: storedToken);

            string statusSuffix;
            if (storedToken is null)
            {
                await _cache.PopulateAsync(snapshot);
                statusSuffix = "full";
            }
            else if (!string.Equals(snapshot.Version, storedVersion, StringComparison.Ordinal))
            {
                snapshot = await _api.GetCatalogSnapshotAsync(since: null);
                await _cache.PopulateAsync(snapshot);
                statusSuffix = "full (version changed)";
            }
            else
            {
                await _cache.ApplyDeltaAsync(snapshot);
                var bookChanges = snapshot.Books?.Count ?? 0;
                var deletes = snapshot.DeletedIds?.Count ?? 0;
                statusSuffix = bookChanges == 0 && deletes == 0
                    ? "delta · no changes"
                    : $"delta · {bookChanges} updated, {deletes} removed";
            }

            // Cleared before RefreshMetaAsync raises StateChanged, so no
            // listener sees fresh meta beside the old error.
            LastSyncError = null;
            LastSyncErrorAt = null;
            // A wishlist failure leaves the catalog result standing.
            var wishlistRefreshed = await WishlistRefresh.TryRefreshAsync(_api.GetWishlistSnapshotAsync, _cache);
            await RefreshMetaAsync();
            return SyncStatusLine.Compose(statusSuffix, snapshot.Series is null, wishlistRefreshed);
        }
        catch (Exception ex)
        {
            LastSyncError = SyncErrorFormatter.Describe(ex);
            LastSyncErrorAt = DateTime.UtcNow;
            Raise();
            throw;
        }
        finally
        {
            IsSyncing = false;
            _syncGate.Release();
            Raise();
        }
    }

    // OnConnectivityChanged fires on a non-UI thread, so marshal here once —
    // every StateChanged subscriber can then touch UI without its own guard.
    private void Raise()
    {
        if (MainThread.IsMainThread)
            StateChanged?.Invoke(this, EventArgs.Empty);
        else
            MainThread.BeginInvokeOnMainThread(() => StateChanged?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>Relative-time label for a last-synced timestamp:
    /// "never" / "just now" / "5m ago" / "2h ago" / "2026-05-12 14:23".
    /// Shared by the status sheet + the SyncChip.</summary>
    public static string FormatAge(DateTime? syncedUtc) => SyncAgeFormatter.FormatAge(syncedUtc);
}
