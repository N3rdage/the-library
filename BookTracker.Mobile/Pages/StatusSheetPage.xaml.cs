using BookTracker.Mobile.Cache.Presentation;
using BookTracker.Mobile.Components;
using BookTracker.Mobile.Services;
using BookTracker.Mobile.Theming;

namespace BookTracker.Mobile.Pages;

public partial class StatusSheetPage : ContentPage
{
    private readonly ISyncService _sync;
    private bool _busy;

    public StatusSheetPage(ISyncService sync)
    {
        InitializeComponent();
        _sync = sync;
        BuildFooter.Text = BuildInfo.DisplayString;
    }

    /// <summary>Resolves the sheet from DI and presents it modally — the single
    /// entry point every tab's sync affordance calls.</summary>
    public static async Task OpenAsync(INavigation nav)
    {
        var services = Application.Current?.Handler?.MauiContext?.Services
            ?? throw new InvalidOperationException("ServiceProvider not available.");
        var sheet = services.GetService(typeof(StatusSheetPage)) as StatusSheetPage
            ?? throw new InvalidOperationException("StatusSheetPage not registered.");
        await nav.PushModalAsync(sheet);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _sync.StateChanged -= OnSyncStateChanged;
        _sync.StateChanged += OnSyncStateChanged;
        // async void — an unhandled throw (e.g. MSAL on RefreshSignInAsync) would
        // crash the app, so guard and render whatever state we have.
        // Both messages can apply at once (a failed launch sync, then a failed
        // status read), so they are joined rather than one replacing the other.
        var messages = new List<string>();
        try
        {
            await _sync.RefreshSignInAsync();
            await _sync.RefreshMetaAsync();
        }
        catch (Exception ex)
        {
            messages.Add($"Couldn't refresh status: {ex.GetType().Name}");
        }
        if (_sync.LastSyncError is { } syncError)
            messages.Add($"Last sync failed {SyncService.FormatAge(_sync.LastSyncErrorAt)}:\n{syncError}");
        if (messages.Count > 0)
            StatusLabel.Text = string.Join("\n\n", messages);
        Render();
    }

    private void Render()
    {
        Busy.IsRunning = _busy;

        RenderConnectivity();

        var meta = _sync.Meta;
        if (meta is not null)
        {
            StatsLabel.Text = $"{meta.BookCount:N0} books · {meta.AuthorCount:N0} authors · "
                + $"{meta.EditionCount:N0} editions · {meta.WishlistCount:N0} on wishlist";
            SyncedAtLabel.Text = $"Last synced {SyncService.FormatAge(meta.SyncedAt)}";
        }
        else
        {
            StatsLabel.Text = "No catalog cached yet.";
            SyncedAtLabel.Text = _sync.IsSignedIn
                ? "Tap Refresh now to load your library."
                : "Sign in, then Refresh, to load your library.";
        }

        // Refresh needs an authenticated session + connectivity.
        RefreshButton.IsEnabled = !_busy && _sync.IsSignedIn && _sync.IsOnline;
        AuthButton.Text = _sync.IsSignedIn ? "Sign out" : "Sign in";
        AuthButton.IsEnabled = !_busy;
        ResetButton.IsEnabled = !_busy;
    }

    // Online or Offline badge; offline adds a muted line saying what still works.
    private void RenderConnectivity()
    {
        ConnectivityRow.Children.Clear();
        if (_sync.IsOnline)
        {
            ConnectivityRow.Children.Add(new Badge("Online", "OnlineBg", "OnlineTx", TablerIcons.Wifi));
            return;
        }

        ConnectivityRow.Children.Add(new Badge("Offline", "MissTagBg", "MissTagTx", TablerIcons.WifiOff));
        var note = new Label
        {
            Text = "Showing your cached library. Refresh needs a connection.",
            FontSize = 12,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        note.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
        ConnectivityRow.Children.Add(note);
    }

    private void OnSyncStateChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(Render);

    protected override void OnDisappearing()
    {
        _sync.StateChanged -= OnSyncStateChanged;
        base.OnDisappearing();
    }

    private async void OnResetClicked(object? sender, EventArgs e)
    {
        var confirmed = await DisplayAlertAsync(
            "Reset local cache?",
            "The next sync downloads the full catalogue again. Wishlist items you marked Bought on this phone lose that mark.",
            "Reset", "Cancel");
        if (!confirmed) return;
        await RunBusyAsync("Resetting…", () => _sync.ResetCacheAsync());
    }

    private async void OnRefreshClicked(object? sender, EventArgs e) =>
        await RunBusyAsync("Syncing…", () => _sync.SyncCatalogAsync());

    private async void OnAuthClicked(object? sender, EventArgs e) =>
        await RunBusyAsync(_sync.IsSignedIn ? "Signing out…" : "Signing in…", async () =>
        {
            if (_sync.IsSignedIn)
            {
                await _sync.SignOutAsync();
                return "Signed out. Cached data is kept.";
            }
            await _sync.SignInAsync();
            return _sync.Meta is null
                ? "Signed in. Tap Refresh now to load your library."
                : "Signed in.";
        });

    private async void OnCloseClicked(object? sender, EventArgs e) =>
        await Navigation.PopModalAsync();

    // Spinner up + buttons disabled while the action runs, then render the
    // returned status line. Mirrors the old MainPage.RunBusyAsync diagnostics.
    private async Task RunBusyAsync(string busyStatus, Func<Task<string>> action)
    {
        _busy = true;
        StatusLabel.Text = busyStatus;
        Render();
        try
        {
            StatusLabel.Text = await action();
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"Failed: {SyncErrorFormatter.Describe(ex)}";
        }
        finally
        {
            _busy = false;
            Render();
        }
    }
}
