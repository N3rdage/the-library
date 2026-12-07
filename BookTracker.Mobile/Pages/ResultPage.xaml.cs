using BookTracker.Mobile.Cache;
using BookTracker.Mobile.Cache.Presentation;
using BookTracker.Mobile.Components;
using BookTracker.Mobile.Services;
using BookTracker.Mobile.Theming;
using BookTracker.Shared.Catalog;
using Microsoft.Maui.Networking;

namespace BookTracker.Mobile.Pages;

// "Do I own this?" result, resolved against the offline cache. Two doors: an
// ISBN (scan, typed ISBN) that does the lookup in OnAppearing, and a book the
// cache already returned (a Find search hit), which renders straight away.
// Token-based + dark. An ISBN cache hit answers at the (this-)edition level. On
// a miss the offline "not found" answer renders at once; when the phone is
// online, Bookcase's GET /api/online/isbn/{isbn} is then asked and its
// work-level answer (OnlineResultFormatter) replaces the "not found" card.
public partial class ResultPage : ContentPage
{
    private readonly ICatalogCache _cache;
    private readonly IHttpClientFactory _httpFactory;
    private readonly IApiClient _api;
    private readonly string? _isbn;
    private readonly BookSnapshot? _book;
    private readonly CancellationTokenSource _cts = new();
    private bool _loaded;

    public ResultPage(ICatalogCache cache, IHttpClientFactory httpFactory, IApiClient api, string isbn)
    {
        InitializeComponent();
        _cache = cache;
        _httpFactory = httpFactory;
        _api = api;
        _isbn = isbn;
        InitIcons();
    }

    // A book already in hand (Find's search hits): no ISBN lookup, no online path.
    public ResultPage(ICatalogCache cache, IHttpClientFactory httpFactory, IApiClient api, BookSnapshot book)
    {
        InitializeComponent();
        _cache = cache;
        _httpFactory = httpFactory;
        _api = api;
        _book = book;
        _isbn = book.Isbns.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i));
        InitIcons();
    }

    private void InitIcons()
    {
        OnlineCoverPlaceholder.Text = TablerIcons.Book;
        WishlistGlyph.Text = TablerIcons.Star;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_loaded) return; // pushed page, fresh per visit
        _loaded = true;
        if (_book is not null) RenderFound(_book);
        else await LookupAsync(_isbn!);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        // Popping mid-load: cancel the enriched-detail, wishlist and online
        // fetches so their UI-thread continuations don't mutate this (now
        // off-stack) page.
        _cts.Cancel();
    }

    private async Task LookupAsync(string isbn)
    {
        StatusLabel.Text = $"Looking up {isbn}…";

        BookSnapshot? book;
        try
        {
            book = await _cache.LookupByIsbnAsync(isbn);
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"Lookup failed: {ex.GetType().Name} — {ex.Message}";
            return;
        }

        StatusLabel.Text = "";
        if (book is null)
        {
            Card.ShowNotFound(isbn);
            AddToLibraryButton.IsVisible = true;
            _ = Card.InAsync(); // answer + motion land together
            _ = ShowWishlistFlagAsync(isbn, _cts.Token);

            // The offline answer is already on screen; the online one only
            // ever replaces it, never delays it.
            if (Connectivity.Current.NetworkAccess == NetworkAccess.Internet)
                _ = LookupOnlineAsync(isbn, _cts.Token);
            return;
        }

        RenderFound(book);
    }

    private void RenderFound(BookSnapshot book)
    {
        var formatted = ContributorFormatter.Format(book.AllAuthors);
        Card.ShowFound(
            book.Title,
            string.IsNullOrEmpty(formatted) ? book.PrimaryAuthor : formatted,
            BookMetaFormatter.FormatBookMeta(book),
            _isbn);
        OpenInAppButton.CommandParameter = book.Id;
        OpenInAppButton.IsVisible = true;
        _ = Card.InAsync(); // answer + motion land together

        var ct = _cts.Token;
        _ = Card.LoadCoverAsync(_cache, _httpFactory, book.Id);
        _ = LoadEnrichedDetailAsync(book.Id, ct);
        if (_isbn is not null) _ = ShowWishlistFlagAsync(_isbn, ct);
    }

    // The flag pops in after the answer card and never delays it; a result
    // landing after the page closed touches nothing.
    private async Task ShowWishlistFlagAsync(string isbn, CancellationToken ct)
    {
        bool wishlisted;
        try { wishlisted = await _cache.IsWishlistedIsbnAsync(isbn); }
        catch { return; } // gravy
        if (!wishlisted || ct.IsCancellationRequested) return;

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (ct.IsCancellationRequested) return;
            WishlistFlag.IsVisible = true;
        });
    }

    private async Task LoadEnrichedDetailAsync(int bookId, CancellationToken ct)
    {
        BookEnrichedDetail? detail;
        try { detail = await _cache.GetBookEnrichedDetailAsync(bookId); }
        catch { return; } // enriched detail is gravy
        if (detail is null || ct.IsCancellationRequested) return;

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (ct.IsCancellationRequested) return;

            // Works: only meaningful for multi-Work compendiums.
            if (detail.Works.Count > 1)
            {
                foreach (var work in detail.Works)
                    WorksLayout.Children.Add(BuildWorkRow(work));
                WorksSection.IsVisible = true;
            }

            // Editions: every owned edition.
            if (detail.Editions.Count > 0)
            {
                EditionsHost.Content = new WorkEditionPanel(_httpFactory, detail.Editions);
                EditionsHost.IsVisible = true;
            }
        });
    }

    private async Task LookupOnlineAsync(string isbn, CancellationToken ct)
    {
        OnlineCheckingLabel.IsVisible = true;
        var lookup = await _api.LookupIsbnOnlineAsync(isbn, ct); // null on any failure
        var answer = OnlineResultFormatter.Decide(lookup, wasOnline: true);

        BookEnrichedDetail? owned = null;
        if (answer.OwnedBookId is int bookId && !ct.IsCancellationRequested)
        {
            try { owned = await _cache.GetBookEnrichedDetailAsync(bookId); }
            catch { /* the owned editions are gravy; the answer still renders */ }
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (ct.IsCancellationRequested) return;
            OnlineCheckingLabel.IsVisible = false;
            if (answer.State == OnlineResultState.Unknown) return; // "not found" stays

            OnlineHeadline.Text = answer.Headline;
            SetLine(OnlineTitle, answer.Title);
            SetLine(OnlineByline, answer.Byline);
            SetLine(OnlineDetails, answer.Details);
            OnlineIsbn.Text = $"ISBN: {isbn}";
            SetLine(OnlineNote, answer.Note);

            if (owned is not null && owned.Editions.Count > 0)
            {
                OnlineEditionsHost.Content = new WorkEditionPanel(_httpFactory, owned.Editions);
                OnlineEditionsHost.IsVisible = true;
            }

            OnlineOpenInAppButton.IsVisible = answer.OwnedBookId is not null;
            OnlineOpenInAppButton.CommandParameter = answer.OwnedBookId;
            OnlineSyncButton.IsVisible = answer.State == OnlineResultState.OwnedSameEdition;
            OnlineAddButton.IsVisible = answer.State == OnlineResultState.NotOwned;

            OtherEditionsTitle.Text = WorkEditionsOrdering.RowTitle;
            OtherEditionsCaption.Text = WorkEditionsOrdering.OnlineOnlyCaption;
            OtherEditionsSection.IsVisible = true;

            Card.IsVisible = false;
            AddToLibraryButton.IsVisible = false;
            OnlineFrame.IsVisible = true;
            _ = OnlineFrame.InAsync();
        });

        if (lookup is not null && !ct.IsCancellationRequested && answer.State != OnlineResultState.Unknown)
            _ = WorkEditionPanel.LoadCoverAsync(_httpFactory, lookup.CoverUrl, OnlineCover, OnlineCoverPlaceholder);

        if (lookup?.WorkKey is { Length: > 0 } workKey && !ct.IsCancellationRequested
            && answer.State != OnlineResultState.Unknown)
            await LoadOtherEditionsAsync(workKey, owned, ct);
    }

    // The row is already on screen disabled; it only ever lights up, and a
    // failed or empty fetch leaves it as it was.
    private async Task LoadOtherEditionsAsync(string workKey, BookEnrichedDetail? owned, CancellationToken ct)
    {
        var editions = await _api.GetWorkEditionsOnlineAsync(workKey, ct); // null on any failure
        if (editions is null || ct.IsCancellationRequested) return;

        var rows = WorkEditionsOrdering.Arrange(editions.Editions, owned?.Editions.Select(e => e.Isbn) ?? []);
        if (rows.Count == 0) return;

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (ct.IsCancellationRequested) return;

            foreach (var row in rows)
                OtherEditionsLayout.Children.Add(BuildOtherEditionRow(row));

            OtherEditionsTitle.SetThemeColor(Label.TextColorProperty, "TextL", "TextD");
            OtherEditionsCaption.Text = rows.Count == 1 ? "1 edition" : $"{rows.Count:N0} editions";
            OtherEditionsChevron.Text = TablerIcons.ChevronRight;
            OtherEditionsChevron.IsVisible = true;
        });
    }

    private void OnOtherEditionsTapped(object? sender, TappedEventArgs e)
    {
        if (!OtherEditionsChevron.IsVisible) return; // disabled: nothing to expand
        OtherEditionsLayout.IsVisible = !OtherEditionsLayout.IsVisible;
        OtherEditionsChevron.Text = OtherEditionsLayout.IsVisible ? TablerIcons.ChevronDown : TablerIcons.ChevronRight;
    }

    private static void SetLine(Label label, string text)
    {
        label.Text = text;
        label.IsVisible = text.Length > 0;
    }

    private static View BuildWorkRow(WorkSnapshot work)
    {
        var byline = work.Contributors is { Count: > 0 }
            ? ContributorFormatter.Format(work.Contributors)
            : null;
        if (string.IsNullOrEmpty(byline)) byline = work.PrimaryAuthor;

        var label = new Label
        {
            Text = string.IsNullOrWhiteSpace(byline) ? work.Title : $"{work.Title} — {byline}",
            FontSize = 13,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        label.SetThemeColor(Label.TextColorProperty, "TextL", "TextD");
        return label;
    }

    private View BuildOtherEditionRow(WorkEditionRow edition)
    {
        var heading = new Label
        {
            Text = string.IsNullOrWhiteSpace(edition.Title) ? "Untitled edition" : edition.Title,
            FontSize = 13,
            FontAttributes = FontAttributes.Bold,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        heading.SetThemeColor(Label.TextColorProperty, "TextL", "TextD");
        var textStack = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { heading },
        };

        var meta = WorkEditionsOrdering.Meta(edition);
        if (meta.Length > 0)
        {
            var metaLabel = new Label { Text = meta, FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };
            metaLabel.SetThemeColor(Label.TextColorProperty, "TextL", "TextD");
            textStack.Children.Add(metaLabel);
        }

        var isbnLabel = new Label
        {
            Text = string.IsNullOrWhiteSpace(edition.Isbn) ? "no ISBN" : edition.Isbn,
            FontSize = 12,
            FontFamily = "Courier New",
            VerticalOptions = LayoutOptions.Center,
        };
        isbnLabel.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
        var isbnLine = new HorizontalStackLayout { Spacing = 6, Children = { isbnLabel } };
        if (edition.IsOwned)
        {
            var check = new Label { FontFamily = "Tabler", FontSize = 14, Text = TablerIcons.Check, VerticalOptions = LayoutOptions.Center };
            check.SetThemeColor(Label.TextColorProperty, "OwnedTxL", "OwnedTxD");
            AutomationProperties.SetIsInAccessibleTree(check, false);
            var owned = new Label { Text = "You own this", FontSize = 12, VerticalOptions = LayoutOptions.Center };
            owned.SetThemeColor(Label.TextColorProperty, "OwnedTxL", "OwnedTxD");
            isbnLine.Children.Add(check);
            isbnLine.Children.Add(owned);
        }
        textStack.Children.Add(isbnLine);

        var row = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = 10,
            MinimumHeightRequest = 44,
        };
        row.Add(WorkEditionPanel.BuildCoverSlot(_httpFactory, edition.CoverUrl), 0, 0);
        row.Add(textStack, 1, 0);
        return row;
    }

    private async void OnOpenInAppClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: int bookId })
        {
            try { await Launcher.Default.OpenAsync(new Uri($"{AppConfig.ApiBaseUrl}/books/{bookId}")); }
            catch (Exception ex) { StatusLabel.Text = $"Couldn't open browser: {ex.Message}"; }
        }
    }

    private async void OnSyncClicked(object? sender, EventArgs e)
    {
        try { await StatusSheetPage.OpenAsync(Navigation); }
        catch (Exception ex) { StatusLabel.Text = $"Couldn't open sync: {ex.Message}"; }
    }

    private async void OnAddToLibraryClicked(object? sender, EventArgs e)
    {
        try { await Launcher.Default.OpenAsync(new Uri($"{AppConfig.ApiBaseUrl}/books/add")); }
        catch (Exception ex) { StatusLabel.Text = $"Couldn't open browser: {ex.Message}"; }
    }
}
