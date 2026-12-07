using BookTracker.Mobile.Cache;
using BookTracker.Mobile.Theming;
using Microsoft.Maui.Controls.Shapes;

namespace BookTracker.Mobile.Components;

/// <summary>
/// The answer card on the result page. <see cref="ShowFound"/> renders the Found
/// variant (FoundBg/FoundBorder, a 64x96 cover, title, authors, stars and status,
/// the mono ISBN and an "In your library" pill); <see cref="ShowNotFound"/> renders the
/// NotFound variant (MissBg/MissBorder, a red text pill, the not-owned line, the mono
/// ISBN and an inert brass "Add to wishlist" button).
/// </summary>
public sealed class ResultCard : ContentView
{
    private Label? _coverPlaceholder;
    private Image? _coverImage;

    public ResultCard()
    {
        IsVisible = false;
    }

    public void ShowFound(string title, string authors, string meta, string? isbn)
    {
        _coverPlaceholder = new Label
        {
            FontFamily = "Tabler",
            FontSize = 28,
            Text = TablerIcons.Book,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        _coverPlaceholder.SetThemeColor(Label.TextColorProperty, "BrassTextL", "BrassTextD");
        AutomationProperties.SetIsInAccessibleTree(_coverPlaceholder, false);
        _coverImage = new Image { IsVisible = false, Aspect = Aspect.AspectFit };
        var coverSlot = new Grid
        {
            WidthRequest = 64,
            HeightRequest = 96,
            VerticalOptions = LayoutOptions.Start,
            Children = { _coverPlaceholder, _coverImage },
        };
        coverSlot.SetThemeColor(VisualElement.BackgroundColorProperty, "CoverMissL", "CoverMissD");

        var text = new VerticalStackLayout { Spacing = 6 };
        var titleLabel = new Label { Text = title, FontSize = 18, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.WordWrap };
        titleLabel.SetThemeColor(Label.TextColorProperty, "TextL", "TextD");
        text.Children.Add(titleLabel);
        AddLine(text, authors, 14, "TextMutedL", "TextMutedD", mono: false);
        AddLine(text, meta, 13, "TextL", "TextD", mono: false);
        AddLine(text, string.IsNullOrWhiteSpace(isbn) ? "" : $"ISBN: {isbn}", 12, "TextMutedL", "TextMutedD", mono: true);
        text.Children.Add(Badge.Owned("In your library"));

        var layout = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = 12,
        };
        layout.Add(coverSlot, 0, 0);
        layout.Add(text, 1, 0);

        Content = BuildCard(layout, "FoundBorder", "FoundBg");
        IsVisible = true;
    }

    public void ShowNotFound(string isbn)
    {
        _coverPlaceholder = null;
        _coverImage = null;

        var stack = new VerticalStackLayout { Spacing = 8 };
        stack.Children.Add(Badge.Missing("Not in your library"));
        AddLine(stack, "You don't own this work in any edition.", 14, "TextL", "TextD", mono: false);
        AddLine(stack, $"ISBN: {isbn}", 12, "TextMutedL", "TextMutedD", mono: true);

        // Parked (RD section 10): the wishlist button does nothing, and says so to screen readers.
        var wishlist = Badge.Brass("Add to wishlist", TablerIcons.Star);
        wishlist.IsEnabled = false;
        SemanticProperties.SetDescription(wishlist, "Add to wishlist, not available yet");
        stack.Children.Add(wishlist);

        Content = BuildCard(stack, "MissBorder", "MissBg");
        IsVisible = true;
    }

    /// <summary>Fetches the book's cover into the Found card; the glyph stays when there is none.</summary>
    public Task LoadCoverAsync(ICatalogCache cache, IHttpClientFactory httpFactory, int bookId) =>
        _coverImage is null || _coverPlaceholder is null
            ? Task.CompletedTask
            : Covers.LoadIntoAsync(cache, httpFactory, bookId, _coverImage, _coverPlaceholder);

    private static Border BuildCard(View content, string borderToken, string backgroundToken)
    {
        var card = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8) },
            Padding = new Thickness(12),
            Content = content,
        };
        card.SetAppTheme<Brush>(
            Border.StrokeProperty,
            new SolidColorBrush(ThemeColors.Get(borderToken + "L")),
            new SolidColorBrush(ThemeColors.Get(borderToken + "D")));
        card.SetThemeColor(VisualElement.BackgroundColorProperty, backgroundToken + "L", backgroundToken + "D");
        return card;
    }

    private static void AddLine(VerticalStackLayout parent, string text, double size, string light, string dark, bool mono)
    {
        if (string.IsNullOrEmpty(text)) return;
        var label = new Label { Text = text, FontSize = size, LineBreakMode = LineBreakMode.WordWrap };
        if (mono) label.FontFamily = "Courier New";
        label.SetThemeColor(Label.TextColorProperty, light, dark);
        parent.Children.Add(label);
    }
}
