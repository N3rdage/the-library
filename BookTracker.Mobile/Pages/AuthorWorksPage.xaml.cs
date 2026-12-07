using BookTracker.Mobile.Cache;
using BookTracker.Mobile.Cache.Presentation;
using BookTracker.Mobile.Components;
using BookTracker.Mobile.Services;
using BookTracker.Mobile.Theming;
using BookTracker.Shared.Catalog;
using Microsoft.Maui.Networking;

namespace BookTracker.Mobile.Pages;

// The works by an author, as BookRows. The owned works render first from the
// cache. When the phone is online, Bookcase's GET /api/online/author-works is
// then asked for the author's bibliography; AuthorWorksMerger adds the works
// the library does not own (muted, "Not owned") and the All · Missing only
// segment appears. Offline, on failure, or while the call is in flight the
// owned list stands alone. Reached from the search flow with a runtime-chosen
// AuthorSnapshot.
public partial class AuthorWorksPage : ContentPage
{
    private readonly ICatalogCache _cache;
    private readonly IHttpClientFactory _httpFactory;
    private readonly IApiClient _api;
    private readonly AuthorSnapshot _author;
    private bool _loaded;
    private bool _missingOnly;
    private CancellationTokenSource? _onlineCts;

    // Owned rows by Book id, built once from the cache and reused when the
    // online list arrives so their covers are not loaded twice.
    private readonly Dictionary<int, BookRow> _ownedCards = [];
    private IReadOnlyList<BookSnapshot> _owned = [];
    private IReadOnlyList<AuthorWorkRow> _rows = [];
    private readonly List<(AuthorWorkRow Row, BookRow Card)> _rowCards = [];
    private Label? _nothingMissingHint;

    public AuthorWorksPage(ICatalogCache cache, IHttpClientFactory httpFactory, IApiClient api, AuthorSnapshot author)
    {
        InitializeComponent();
        _cache = cache;
        _httpFactory = httpFactory;
        _api = api;
        _author = author;
        Title = author.Name;
        HeaderLabel.Text = AuthorWorksMerger.OwnedSummary(author.BookCount);
        UpdateScopeButtons();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_loaded) return; // pushed page, fresh instance per visit — load once
        _loaded = true;
        _ = ((VisualElement)Content).InAsync(); // soften the push
        await ShowAliasHintAsync();
        await LoadWorksAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        // Popping mid-call: cancel the online fetch so its UI-thread
        // continuation doesn't mutate this (now off-stack) page.
        _onlineCts?.Cancel();
    }

    // An alias author's list rolls up to the canonical author. The cache cannot
    // list an author's aliases, so only the alias side shows a hint.
    private async Task ShowAliasHintAsync()
    {
        if (_author.Id == _author.CanonicalId) return;
        var matches = await _cache.SearchAuthorsAsync(_author.Name, 20);
        var canonicalName = matches.FirstOrDefault(a => a.Id == _author.CanonicalId)?.Name;
        AliasHintLabel.Text = AuthorWorksMerger.AliasHint(_author, canonicalName);
        AliasHintLabel.IsVisible = true;
    }

    private async Task LoadWorksAsync()
    {
        WorksLayout.Children.Clear();
        var spinner = new ActivityIndicator { IsRunning = true, HorizontalOptions = LayoutOptions.Center };
        spinner.SetThemeColor(ActivityIndicator.ColorProperty, "LeatherL", "LeatherD");
        WorksLayout.Children.Add(spinner);

        IReadOnlyList<BookSnapshot> books;
        try
        {
            books = await _cache.LookupByAuthorAsync(_author.CanonicalId);
        }
        catch (Exception)
        {
            WorksLayout.Children.Clear();
            WorksLayout.Children.Add(new EmptyState { Text = "Couldn't load your books. Close this page and try again." });
            return;
        }

        _owned = books;
        WorksLayout.Children.Clear();
        HeaderLabel.Text = AuthorWorksMerger.OwnedSummary(books.Count);

        if (books.Count == 0)
        {
            WorksLayout.Children.Add(new EmptyState { Text = "No books in your library for this author." });
        }
        else
        {
            foreach (var book in books)
            {
                var card = BuildBookCard(book);
                _ownedCards[book.Id] = card;
                WorksLayout.Children.Add(card);
            }
        }

        // The owned list is already on screen; the online list only ever
        // adds to it, never delays it.
        if (Connectivity.Current.NetworkAccess == NetworkAccess.Internet)
        {
            _onlineCts = new CancellationTokenSource();
            _ = LoadOnlineAsync(_onlineCts.Token);
        }
    }

    private async Task LoadOnlineAsync(CancellationToken ct)
    {
        var online = await _api.GetAuthorWorksOnlineAsync(_author.Name, ct); // null on any failure
        if (online is null || online.Works.Count == 0 || ct.IsCancellationRequested) return;

        var rows = AuthorWorksMerger.Merge(_owned, online.Works);

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (ct.IsCancellationRequested) return;

            _rows = rows;
            _rowCards.Clear();
            WorksLayout.Children.Clear();
            foreach (var row in _rows)
            {
                var card = row.OwnedBook is { } book && _ownedCards.TryGetValue(book.Id, out var built)
                    ? built
                    : BuildOnlineCard(row);
                _rowCards.Add((row, card));
                WorksLayout.Children.Add(card);
            }

            _nothingMissingHint = Hint(AuthorWorksMerger.NothingMissingHint);
            WorksLayout.Children.Add(_nothingMissingHint);

            HeaderLabel.Text = AuthorWorksMerger.Summary(_rows);
            ApplyScope();
            ScopeSegment.IsVisible = true;
            _ = WorksLayout.InAsync(rise: 8);
        });
    }

    // ---- scope ----

    private void OnScopeAll(object? sender, EventArgs e) { _missingOnly = false; UpdateScopeButtons(); ApplyScope(); }
    private void OnScopeMissing(object? sender, EventArgs e) { _missingOnly = true; UpdateScopeButtons(); ApplyScope(); }

    // Shows the cards AuthorWorksMerger.Filter keeps; the cards are built once.
    private void ApplyScope()
    {
        var visible = new HashSet<AuthorWorkRow>(
            AuthorWorksMerger.Filter(_rows, _missingOnly), ReferenceEqualityComparer.Instance);
        foreach (var (row, card) in _rowCards)
            card.IsVisible = visible.Contains(row);
        if (_nothingMissingHint is not null)
            _nothingMissingHint.IsVisible = _missingOnly && visible.Count == 0;
    }

    private void UpdateScopeButtons()
    {
        Style(ScopeAllButton, !_missingOnly);
        Style(ScopeMissingButton, _missingOnly);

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

    // ---- rows ----

    private static Label Hint(string text)
    {
        var label = new Label
        {
            Text = text,
            FontSize = 14,
            HorizontalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.WordWrap,
            Margin = new Thickness(0, 16, 0, 0),
        };
        label.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
        return label;
    }

    private BookRow BuildBookCard(BookSnapshot book)
    {
        var row = new BookRow(book.Title, BookMetaFormatter.FormatBookMeta(book), Badge.Owned());
        row.Tapped += async (_, _) => await Navigation.PushAsync(new ResultPage(_cache, _httpFactory, _api, book));
        _ = row.LoadCoverAsync(_cache, _httpFactory, book.Id);
        return row;
    }

    // A row from the online list: a work the library does not own (muted, no
    // action), or one Bookcase reports as owned that the cache does not hold
    // yet (opens the web book detail).
    private BookRow BuildOnlineCard(AuthorWorkRow row)
    {
        if (row.OwnedBookId is int bookId)
        {
            var owned = new BookRow(row.Title, AuthorWorksMerger.NotSyncedMeta, Badge.Owned());
            owned.Tapped += async (_, _) => await OpenInAppAsync(bookId);
            return owned;
        }

        return new BookRow(row.Title, AuthorWorksMerger.MissingMeta(row)) { Opacity = 0.8 };
    }

    private async Task OpenInAppAsync(int bookId)
    {
        try
        {
            await Launcher.Default.OpenAsync(new Uri($"{AppConfig.ApiBaseUrl}/books/{bookId}"));
        }
        catch (Exception ex)
        {
            var toast = new Label
            {
                Text = $"Couldn't open browser: {ex.Message}",
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 8),
            };
            toast.SetThemeColor(Label.TextColorProperty, "MissTagTxL", "MissTagTxD");
            WorksLayout.Children.Insert(0, toast);
        }
    }
}
