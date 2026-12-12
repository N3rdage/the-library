using BookTracker.Mobile.Cache;
using BookTracker.Mobile.Cache.Presentation;
using BookTracker.Mobile.Theming;
using BookTracker.Shared.Catalog;

namespace BookTracker.Mobile.Components;

/// <summary>
/// A card-styled list headed "You own this work as": one row per owned edition with a
/// <c>ti-check</c> glyph, the format (plus the ordinal edition when there is one), the
/// mono ISBN and a 40x60 cover slot.
/// </summary>
public sealed class WorkEditionPanel : ContentView
{
    public WorkEditionPanel(IHttpClientFactory httpFactory, IEnumerable<EditionSnapshot> editions)
    {
        var header = new Label { Text = "You own this work as", FontSize = 12, FontAttributes = FontAttributes.Bold };
        header.SetThemeColor(Label.TextColorProperty, "BrassTextL", "BrassTextD");

        var rows = new VerticalStackLayout { Spacing = 8, Children = { header } };
        foreach (var edition in editions)
            rows.Children.Add(BuildRow(httpFactory, edition));

        Content = new Border
        {
            Style = (Style)Application.Current!.Resources["Card"],
            Content = rows,
        };
    }

    private static View BuildRow(IHttpClientFactory httpFactory, EditionSnapshot edition)
    {
        var check = new Label
        {
            FontFamily = "Tabler",
            FontSize = 16,
            Text = TablerIcons.Check,
            VerticalOptions = LayoutOptions.Center,
        };
        check.SetThemeColor(Label.TextColorProperty, "OwnedTxL", "OwnedTxD");
        AutomationProperties.SetIsInAccessibleTree(check, false);

        var format = EditionFormatName.FormatPrettyName(edition.Format);
        var formatText = edition.EditionNumber is int n
            ? $"{format} · {BookTracker.Shared.Formatting.OrdinalFormatter.OrdinalEdition(n)}"
            : format;
        var formatLabel = new Label { Text = formatText, FontSize = 14, FontAttributes = FontAttributes.Bold };
        formatLabel.SetThemeColor(Label.TextColorProperty, "TextL", "TextD");
        var isbnLabel = new Label
        {
            Text = string.IsNullOrWhiteSpace(edition.Isbn) ? "no ISBN" : edition.Isbn,
            FontSize = 12,
            FontFamily = "Courier New",
        };
        isbnLabel.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
        var text = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { formatLabel, isbnLabel },
        };

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 10,
            MinimumHeightRequest = 44,
        };
        row.Add(check, 0, 0);
        row.Add(text, 1, 0);
        row.Add(BuildCoverSlot(httpFactory, edition.CoverUrl), 2, 0);
        return row;
    }

    /// <summary>
    /// A 40x60 thumbnail slot. Edition thumbs use the edition CoverUrl directly (no disk
    /// cache: EnsureCoverCachedAsync keys on Book.Id and would clobber the main cover).
    /// </summary>
    public static Grid BuildCoverSlot(IHttpClientFactory httpFactory, string? coverUrl)
    {
        var placeholder = new Label
        {
            FontFamily = "Tabler",
            FontSize = 16,
            Text = TablerIcons.Book,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        placeholder.SetThemeColor(Label.TextColorProperty, "BrassTextL", "BrassTextD");
        AutomationProperties.SetIsInAccessibleTree(placeholder, false);
        var image = new Image { IsVisible = false, Aspect = Aspect.AspectFit };
        var slot = new Grid
        {
            WidthRequest = 40,
            HeightRequest = 60,
            VerticalOptions = LayoutOptions.Start,
            Children = { placeholder, image },
        };
        slot.SetThemeColor(VisualElement.BackgroundColorProperty, "CoverMissL", "CoverMissD");
        _ = LoadCoverAsync(httpFactory, coverUrl, image, placeholder);
        return slot;
    }

    /// <summary>Downloads a cover URL into an image; the placeholder stays on any failure.
    /// Makes the same URL and pixel-cap checks as <see cref="Covers.LoadUrlIntoAsync"/>.</summary>
    public static async Task LoadCoverAsync(IHttpClientFactory httpFactory, string? coverUrl, Image target, Label placeholder)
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
                target.IsVisible = true;
                placeholder.IsVisible = false;
            });
        }
        catch { /* placeholder stays */ }
    }
}
