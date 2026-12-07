using BookTracker.Mobile.Cache;
using BookTracker.Mobile.Cache.Presentation;
using BookTracker.Mobile.Components;
using BookTracker.Mobile.Services;
using BookTracker.Mobile.Theming;
using BookTracker.Shared.Wishlist;

namespace BookTracker.Mobile.Pages;

public partial class WishlistPage : ContentPage
{
    private readonly ICatalogCache _cache;
    private readonly IApiClient _api;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ISyncService _sync;

    private IReadOnlyList<WishlistItemSnapshot> _items = [];
    private DateTime? _loadedSyncedAt;
    private enum Sort { Priority, Author, Series }
    private Sort _sort = Sort.Priority;

    public WishlistPage(ICatalogCache cache, IApiClient api, IHttpClientFactory httpFactory, ISyncService sync)
    {
        InitializeComponent();
        _cache = cache;
        _api = api;
        _httpFactory = httpFactory;
        _sync = sync;
        _sync.StateChanged += (_, _) => MainThread.BeginInvokeOnMainThread(OnSyncStateChanged);
        UpdateSortButtons();
        RefreshSyncChip();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        RefreshSyncChip();
        _ = ((VisualElement)Content).InAsync(rise: 6); // tab cross-fade
        await LoadFromCacheAsync();
    }

    private void RefreshSyncChip() =>
        Chip.Update(_sync.IsOnline, _sync.IsSyncing, SyncService.FormatAge(_sync.Meta?.SyncedAt));

    // A finished sync refreshes the cached wishlist; reload when one landed
    // since the last load, not on every connectivity flip.
    private async void OnSyncStateChanged()
    {
        RefreshSyncChip();
        if (_sync.IsSyncing || _sync.Meta?.SyncedAt == _loadedSyncedAt) return;
        await LoadFromCacheAsync();
    }

    private async void OnSyncChipTapped(object? sender, EventArgs e) =>
        await StatusSheetPage.OpenAsync(Navigation);

    private async Task LoadFromCacheAsync()
    {
        try
        {
            _loadedSyncedAt = _sync.Meta?.SyncedAt;
            _items = await _cache.GetWishlistAsync();
            Render();
        }
        catch (Exception ex)
        {
            _items = [];
            SortSegment.IsVisible = false;
            Empty.IsVisible = false;
            StatusLabel.Text = $"Couldn't read cached wishlist: {ex.GetType().Name}";
        }
    }

    private void OnSortPriority(object? sender, EventArgs e) { _sort = Sort.Priority; UpdateSortButtons(); Render(); }
    private void OnSortAuthor(object? sender, EventArgs e) { _sort = Sort.Author; UpdateSortButtons(); Render(); }
    private void OnSortSeries(object? sender, EventArgs e) { _sort = Sort.Series; UpdateSortButtons(); Render(); }

    private void Render()
    {
        ItemsLayout.Children.Clear();
        SortSegment.IsVisible = _items.Count > 0;

        Empty.IsVisible = _items.Count == 0;
        if (_items.Count == 0)
        {
            Empty.Text = "Wishlist empty. Tap Refresh wishlist to pull from the server, or add books from Bookcase web.";
            StatusLabel.Text = "";
            return;
        }
        StatusLabel.Text = $"{_items.Count} {(_items.Count == 1 ? "book" : "books")} on your wishlist.";

        switch (_sort)
        {
            case Sort.Priority:
                // High → Medium → Low(/other) buckets, each titled, rows by title.
                foreach (var (label, rows) in WishlistOrdering.ByPriority(_items))
                {
                    ItemsLayout.Children.Add(GroupHeader(label));
                    foreach (var it in rows) ItemsLayout.Children.Add(BuildItemRow(it));
                }
                break;

            case Sort.Author:
                foreach (var it in WishlistOrdering.ByAuthor(_items))
                    ItemsLayout.Children.Add(BuildItemRow(it));
                break;

            case Sort.Series:
                // Series members first, grouped by series and in reading order;
                // standalone wishlist entries fall to the end, by title.
                foreach (var it in WishlistOrdering.BySeries(_items))
                    ItemsLayout.Children.Add(BuildItemRow(it));
                break;
        }
    }

    private Label GroupHeader(string text)
    {
        var label = new Label
        {
            Text = text,
            FontSize = 12,
            FontAttributes = FontAttributes.Bold,
            Margin = new Thickness(0, 8, 0, 0),
        };
        label.SetThemeColor(Label.TextColorProperty, "BrassTextL", "BrassTextD");
        return label;
    }

    private void UpdateSortButtons()
    {
        Style(SortPriorityButton, _sort == Sort.Priority);
        Style(SortAuthorButton, _sort == Sort.Author);
        Style(SortSeriesButton, _sort == Sort.Series);

        static void Style(Button b, bool active)
        {
            if (active)
            {
                b.BackgroundColor = ThemeColors.Get("Brass");
                b.TextColor = ThemeColors.Get("InkOnBrass");
            }
            else
            {
                b.SetThemeColor(Button.BackgroundColorProperty, "SurfaceL", "SurfaceD");
                b.SetThemeColor(Button.TextColorProperty, "TextMutedL", "TextMutedD");
            }
        }
    }

    private View BuildItemRow(WishlistItemSnapshot item)
    {
        var badges = new HorizontalStackLayout { Spacing = 6 };
        badges.Children.Add(PriorityBadge(item.Priority));
        if (item.SeriesId is not null && item.SeriesOrder is int seriesOrder)
        {
            // Series-order pill: chip surface + brass text (wishlist items
            // carry a plain int order — no interquel display label).
            badges.Children.Add(new Badge($"#{seriesOrder}", "ChipBg", "BrassText"));
        }

        var boughtButton = new Button
        {
            Text = "Bought",
            HeightRequest = 40,
            // Brass + ink-on-brass are mode-stable (the killer-accent pairing).
            BackgroundColor = ThemeColors.Get("Brass"),
            TextColor = ThemeColors.Get("InkOnBrass"),
            FontSize = 13,
            CornerRadius = 8,
            VerticalOptions = LayoutOptions.Center,
            WidthRequest = 88,
        };
        var row = new BookRow(item.Title, item.Author, boughtButton, badges);
        boughtButton.Clicked += async (_, _) => await OnBoughtAsync(item.Id, row);

        // Wishlist covers are not disk-cached; the bytes stream per render.
        _ = row.LoadCoverUrlAsync(_httpFactory, item.CoverUrl);
        return row;
    }

    // Priority → status-tag token pair (High = miss-tag red, Medium = warn
    // amber, Low/other = owned green), each dark-mode aware.
    private static Badge PriorityBadge(string priority) => priority switch
    {
        "High" => new Badge(priority, "MissTagBg", "MissTagTx"),
        "Medium" => new Badge(priority, "WarnBg", "WarnTx"),
        _ => new Badge(priority, "OwnedBg", "OwnedTx"),
    };

    private async Task OnBoughtAsync(int itemId, View row)
    {
        // Fired from an async-void click lambda — an unhandled throw here would
        // tear down the process, so a cache-write failure must surface, not crash.
        try
        {
            // Fade the row out and animate its height to 0, then reload (the
            // rebuilt list no longer carries the bought item).
            await row.CollapseAsync();
            await _cache.MarkBoughtLocallyAsync(itemId);
            await LoadFromCacheAsync();
        }
        catch (Exception ex)
        {
            // The row has already collapsed; rebuild the list so an item the
            // write did not mark comes back, then say what failed.
            await LoadFromCacheAsync();
            StatusLabel.Text = $"Couldn't mark as bought: {ex.GetType().Name}";
        }
    }

    private async void OnRefreshClicked(object? sender, EventArgs e)
    {
        Busy.IsRunning = true;
        RefreshButton.IsEnabled = false;
        StatusLabel.Text = "Refreshing wishlist…";
        try
        {
            await WishlistRefresh.RefreshAsync(_api.GetWishlistSnapshotAsync, _cache);
            await LoadFromCacheAsync();
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"Refresh failed: {ex.GetType().Name} — {ex.Message}";
        }
        finally
        {
            Busy.IsRunning = false;
            RefreshButton.IsEnabled = true;
        }
    }
}
