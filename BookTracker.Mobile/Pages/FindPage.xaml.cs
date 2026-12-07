using BookTracker.Mobile.Cache;
using BookTracker.Mobile.Cache.Presentation;
using BookTracker.Mobile.Components;
using BookTracker.Mobile.Services;
using BookTracker.Mobile.Theming;
using BookTracker.Shared.Catalog;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Devices;
using ZXing.Net.Maui;

namespace BookTracker.Mobile.Pages;

// Unified Find tab: debounced search of the owned library (authors + works),
// an ISBN auto-detect path → ResultPage, and a scan button. Replaces MainPage
// + AuthorSearchPage + TitleSearchPage. Token-based + dark.
public partial class FindPage : ContentPage
{
    private static readonly TimeSpan DebounceWindow = TimeSpan.FromMilliseconds(250);
    private const int MinQueryLength = 2;
    private const int ResultLimit = 30;

    private readonly ICatalogCache _cache;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ISyncService _sync;
    private readonly IApiClient _api; // handed to ResultPage for its online lookup

    private CancellationTokenSource? _searchCts;
    private IReadOnlyList<AuthorSnapshot> _authors = [];
    private IReadOnlyList<BookSnapshot> _works = [];
    private string _query = "";
    private enum Scope { All, Authors, Works }
    private Scope _scope = Scope.All;

    // Inline scanner state. ZXing fires OnBarcodesDetected on a background thread
    // and re-fires while a code stays in frame (and can deliver a misread then
    // the real read), so _scanHandled gates navigation to the first detection of
    // each camera session; it resets when the camera is re-opened.
    private bool _cameraExpanded;
    private int _scanHandled; // 0 = ready, 1 = a scan already navigated (Interlocked)

    // ISBN auto-open gate: a typed ISBN opens its ResultPage once, whether via the
    // debounced auto-open or Enter (or both racing). Reset when the text changes
    // or the page reappears.
    private int _isbnOpened; // 0 = ready, 1 = an ISBN already navigated (Interlocked)

    public FindPage(ICatalogCache cache, IHttpClientFactory httpFactory, ISyncService sync, IApiClient api)
    {
        InitializeComponent();
        _cache = cache;
        _httpFactory = httpFactory;
        _sync = sync;
        _api = api;
        _sync.StateChanged += (_, _) => MainThread.BeginInvokeOnMainThread(RefreshSyncChip);
        ScopeBar.Labels = ["All", "Authors", "Works"];
        RefreshSyncChip();

        // Book barcodes only — EAN-13 (ISBN-13) + the rare EAN-8.
        Reader.Options = new BarcodeReaderOptions
        {
            Formats = BarcodeFormat.Ean13 | BarcodeFormat.Ean8,
            AutoRotate = true,
            Multiple = false,
        };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Interlocked.Exchange(ref _isbnOpened, 0);
        RefreshSyncChip();
        // Soften Shell's instant tab switch with a content cross-fade.
        _ = ((VisualElement)Content).InAsync(rise: 6);
        // Focus the field — delayed because an early Focus() is a no-op before
        // the Android layout pass completes.
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), () => SearchEntry.Focus());
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _searchCts?.Cancel();
        // Stop + collapse the camera when leaving the tab so we never hold it
        // open in the background.
        if (_cameraExpanded) CollapseCamera();
    }

    private void RefreshSyncChip() =>
        Chip.Update(_sync.IsOnline, _sync.IsSyncing, SyncService.FormatAge(_sync.Meta?.SyncedAt));

    private async void OnSyncChipTapped(object? sender, EventArgs e) =>
        await StatusSheetPage.OpenAsync(Navigation);

    private async void OnScanClicked(object? sender, EventArgs e)
    {
        if (_cameraExpanded) { CollapseCamera(); return; }

        // Runtime CAMERA permission — manifest alone isn't enough on Android 6+.
        var status = await Permissions.CheckStatusAsync<Permissions.Camera>();
        if (status != PermissionStatus.Granted)
            status = await Permissions.RequestAsync<Permissions.Camera>();
        if (status != PermissionStatus.Granted)
        {
            ResultsLayout.Children.Clear();
            ScopeBar.IsVisible = false;
            ResultsLayout.Children.Add(Hint("Camera permission denied. Type an ISBN to look it up instead."));
            return;
        }

        _cameraExpanded = true;
        _scanHandled = 0; // fresh camera session — allow one navigation
        CameraRow.Height = new GridLength(220); // open the bounded strip
        CameraSection.IsVisible = true;
        Reader.IsDetecting = true;
        ScanGlyph.Text = TablerIcons.X;
        SemanticProperties.SetDescription(ScanButton, "Close scanner");
    }

    private void CollapseCamera()
    {
        _cameraExpanded = false;
        Reader.IsDetecting = false;
        CameraSection.IsVisible = false;
        CameraRow.Height = new GridLength(0); // reclaim the strip
        ScanGlyph.Text = TablerIcons.Barcode;
        SemanticProperties.SetDescription(ScanButton, "Scan barcode");
    }

    private async void OnBarcodesDetected(object? sender, BarcodeDetectionEventArgs e)
    {
        // Fires on a background thread + re-fires while the code stays in frame.
        var raw = (e.Results.FirstOrDefault()?.Value ?? "").Trim();
        if (string.IsNullOrEmpty(raw)) return;

        // First detection of the session wins — a second concurrent callback
        // (e.g. a misread then the real read) must not stack a second ResultPage.
        if (Interlocked.Exchange(ref _scanHandled, 1) == 1) return;

        var isbn = IsbnInput.CleanIsbn(raw);
        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            // Confirm the read before the result renders: a haptic tick + a quick
            // reticle pulse (both no-op under reduced motion / unsupported haptics).
            try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { /* no haptic motor */ }
            await ReticleBox.PulseAsync();
            CollapseCamera();
            await Navigation.PushAsync(new ResultPage(_cache, _httpFactory, _api, isbn));
        });
    }

    private async void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        var query = (e.NewTextValue ?? "").Trim();
        _searchCts?.Cancel();
        _searchCts?.Dispose(); // singleton tab — don't leak a CTS per keystroke
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;
        Interlocked.Exchange(ref _isbnOpened, 0); // new text: a new ISBN may open

        if (IsbnInput.LooksLikeIsbn(query))
        {
            // ISBN path — don't search authors/works. A complete, checksum-valid
            // ISBN opens after the debounce (a user still typing cancels it);
            // anything else resolves on Enter/Search.
            ResultsLayout.Children.Clear();
            ScopeBar.IsVisible = false;
            if (!IsbnInput.ShouldAutoOpen(query))
            {
                ResultsLayout.Children.Add(Hint("Press Enter to look up this ISBN."));
                return;
            }
            try
            {
                await Task.Delay(DebounceWindow, ct);
                if (ct.IsCancellationRequested) return;
                await OpenIsbnAsync(query);
            }
            catch (TaskCanceledException) { /* typed past the debounce */ }
            return;
        }
        if (query.Length < MinQueryLength)
        {
            ResultsLayout.Children.Clear();
            ScopeBar.IsVisible = false;
            return;
        }

        try
        {
            await Task.Delay(DebounceWindow, ct);
            if (ct.IsCancellationRequested) return;
            var authors = await _cache.SearchAuthorsAsync(query, ResultLimit);
            if (ct.IsCancellationRequested) return;
            var works = await _cache.SearchBooksByTitleAsync(query, ResultLimit);
            if (ct.IsCancellationRequested) return;

            _authors = authors;
            _works = works;
            _query = query;
            RenderResults();
        }
        catch (TaskCanceledException) { /* typed past the debounce */ }
        catch (Exception ex)
        {
            ResultsLayout.Children.Clear();
            ScopeBar.IsVisible = false;
            var error = new Label { Text = $"Search failed: {ex.GetType().Name} — {ex.Message}", FontSize = 14, LineBreakMode = LineBreakMode.WordWrap };
            error.SetThemeColor(Label.TextColorProperty, "MissTagTxL", "MissTagTxD");
            ResultsLayout.Children.Add(error);
        }
    }

    private async void OnSearchCompleted(object? sender, EventArgs e)
    {
        var query = (SearchEntry.Text ?? "").Trim();
        if (!IsbnInput.LooksLikeIsbn(query)) return;
        _searchCts?.Cancel(); // a pending auto-open must not follow Enter
        await OpenIsbnAsync(query);
    }

    // The single door to a typed ISBN's ResultPage, shared by auto-open and Enter.
    private async Task OpenIsbnAsync(string query)
    {
        if (Interlocked.Exchange(ref _isbnOpened, 1) == 1) return;
        await Navigation.PushAsync(new ResultPage(_cache, _httpFactory, _api, IsbnInput.CleanIsbn(query)));
    }

    private void RenderResults()
    {
        ResultsLayout.Children.Clear();
        var hasAny = _authors.Count > 0 || _works.Count > 0;
        ScopeBar.IsVisible = hasAny;

        if (!hasAny)
        {
            ResultsLayout.Children.Add(new EmptyState { Text = $"Nothing in your library matching \"{_query}\"." });
            return;
        }

        if (_scope != Scope.Works && _authors.Count > 0)
        {
            ResultsLayout.Children.Add(GroupHeader($"Authors · {_authors.Count}"));
            foreach (var a in _authors) ResultsLayout.Children.Add(BuildAuthorCard(a));
        }
        if (_scope != Scope.Authors && _works.Count > 0)
        {
            ResultsLayout.Children.Add(GroupHeader($"Works · {_works.Count}"));
            foreach (var b in _works) ResultsLayout.Children.Add(BuildWorkCard(b));
        }

        // Reveal the freshly-bound results as a group (decorates, never gates).
        _ = ResultsLayout.InAsync(rise: 8);
    }

    private void OnScopeChanged(object? sender, EventArgs e)
    {
        _scope = (Scope)ScopeBar.SelectedIndex;
        RenderResults();
    }

    // ---- rows ----

    private Label GroupHeader(string text)
    {
        var label = new Label { Text = text, FontSize = 12, FontAttributes = FontAttributes.Bold, Margin = new Thickness(0, 8, 0, 0) };
        label.SetThemeColor(Label.TextColorProperty, "BrassTextL", "BrassTextD");
        return label;
    }

    private Label Hint(string text)
    {
        var label = new Label { Text = text, FontSize = 14, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.WordWrap, Margin = new Thickness(0, 16, 0, 0) };
        label.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
        return label;
    }

    private View BuildAuthorCard(AuthorSnapshot author)
    {
        var name = new Label { Text = author.Name, FontSize = 16, FontAttributes = FontAttributes.Bold };
        name.SetThemeColor(Label.TextColorProperty, "TextL", "TextD");
        var count = new Label { Text = author.BookCount == 1 ? "1 book" : $"{author.BookCount:N0} books", FontSize = 13 };
        count.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");

        var border = new Border
        {
            Style = (Style)Application.Current!.Resources["Card"],
            Padding = new Thickness(14, 12),
            Content = new VerticalStackLayout { Spacing = 4, Children = { name, count } },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await Navigation.PushAsync(new AuthorWorksPage(_cache, _httpFactory, _api, author));
        border.GestureRecognizers.Add(tap);
        return border;
    }

    private View BuildWorkCard(BookSnapshot book)
    {
        var titleLabel = new Label { Text = book.Title, FontSize = 16, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.WordWrap };
        titleLabel.SetThemeColor(Label.TextColorProperty, "TextL", "TextD");
        var metaLabel = new Label { Text = BookMetaFormatter.FormatBookMeta(book), FontSize = 13, LineBreakMode = LineBreakMode.WordWrap };
        metaLabel.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");

        var coverPlaceholder = new Label { Text = "📖", FontSize = 24, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        coverPlaceholder.SetThemeColor(Label.TextColorProperty, "BrassTextL", "BrassTextD");
        var coverImage = new Image { IsVisible = false, Aspect = Aspect.AspectFit };
        var coverSlot = new Grid { WidthRequest = 56, HeightRequest = 84, VerticalOptions = LayoutOptions.Start, Children = { coverPlaceholder, coverImage } };
        coverSlot.SetThemeColor(Grid.BackgroundColorProperty, "CoverMissL", "CoverMissD");

        var layout = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 12 };
        layout.Add(coverSlot, 0, 0);
        layout.Add(new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { titleLabel, metaLabel } }, 1, 0);

        var border = new Border
        {
            Style = (Style)Application.Current!.Resources["Card"],
            Padding = new Thickness(12, 10),
            Content = layout,
        };
        // Search hits are owned books — tap deep-links to the web detail.
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await OpenInAppAsync(book.Id);
        border.GestureRecognizers.Add(tap);

        _ = Covers.LoadIntoAsync(_cache, _httpFactory, book.Id, coverImage, coverPlaceholder);
        return border;
    }

    private async Task OpenInAppAsync(int bookId)
    {
        try { await Launcher.Default.OpenAsync(new Uri($"{AppConfig.ApiBaseUrl}/books/{bookId}")); }
        catch { /* best-effort */ }
    }
}
