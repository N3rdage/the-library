using BookTracker.Mobile.Cache;
using BookTracker.Mobile.Theming;

namespace BookTracker.Mobile.Components;

/// <summary>
/// A book in a list, on a card: a cover slot (the <c>ti-book</c> glyph until the
/// async image arrives), a bold title, an optional meta line and an optional
/// trailing view (a <see cref="Badge"/>, chevron or action).
/// <see cref="Tapped"/> fires on a tap anywhere on the row.
/// </summary>
public sealed class BookRow : ContentView
{
    private readonly Label _placeholder;
    private readonly Image _image;

    public event EventHandler? Tapped;

    public BookRow(string title, string? meta = null, View? trailing = null, View? badges = null)
    {
        _placeholder = new Label
        {
            FontFamily = "Tabler",
            FontSize = 24,
            Text = TablerIcons.Book,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        _placeholder.SetThemeColor(Label.TextColorProperty, "BrassTextL", "BrassTextD");
        AutomationProperties.SetIsInAccessibleTree(_placeholder, false);
        _image = new Image { IsVisible = false, Aspect = Aspect.AspectFit };
        var coverSlot = new Grid { WidthRequest = 56, HeightRequest = 84, VerticalOptions = LayoutOptions.Start, Children = { _placeholder, _image } };
        coverSlot.SetThemeColor(VisualElement.BackgroundColorProperty, "CoverMissL", "CoverMissD");

        var titleLabel = new Label { Text = title, FontSize = 15, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.WordWrap };
        titleLabel.SetThemeColor(Label.TextColorProperty, "TextL", "TextD");
        var text = new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { titleLabel } };
        if (!string.IsNullOrEmpty(meta))
        {
            var metaLabel = new Label { Text = meta, FontSize = 13, LineBreakMode = LineBreakMode.WordWrap };
            metaLabel.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
            text.Children.Add(metaLabel);
        }

        if (badges is not null) text.Children.Add(badges);

        var layout = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 12,
        };
        layout.Add(coverSlot, 0, 0);
        layout.Add(text, 1, 0);
        if (trailing is not null) layout.Add(trailing, 2, 0);

        var card = new Border
        {
            Style = (Style)Application.Current!.Resources["Card"],
            Padding = new Thickness(12, 10),
            Content = layout,
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Tapped?.Invoke(this, EventArgs.Empty);
        card.GestureRecognizers.Add(tap);
        Content = card;
    }

    /// <summary>Fetches the book's cover into the slot; the glyph stays when there is none.</summary>
    public Task LoadCoverAsync(ICatalogCache cache, IHttpClientFactory httpFactory, int bookId) =>
        Covers.LoadIntoAsync(cache, httpFactory, bookId, _image, _placeholder);

    /// <summary>Streams a cover from a URL into the slot (wishlist items have a
    /// URL, not a book id); the glyph stays when there is none or the fetch fails.</summary>
    public Task LoadCoverUrlAsync(IHttpClientFactory httpFactory, string? coverUrl) =>
        Covers.LoadUrlIntoAsync(httpFactory, coverUrl, _image, _placeholder);
}
