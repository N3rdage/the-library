using BookTracker.Mobile.Theming;
using Microsoft.Maui.Controls.Shapes;

namespace BookTracker.Mobile.Components;

/// <summary>
/// A small pill tag with an optional leading Tabler glyph. The colour pair is two
/// theme-token prefixes (for example "OwnedBg" / "OwnedTx" resolve to OwnedBgL/D and
/// OwnedTxL/D); <see cref="Owned"/>, <see cref="Missing"/> and <see cref="Brass"/>
/// build the Owned, MissTag-text and brass-fill variants.
/// </summary>
public sealed class Badge : ContentView
{
    private readonly Label _label;
    private readonly Label? _glyph;
    private readonly Border _pill;

    public Badge(string text, string backgroundToken, string textToken, string? glyph = null)
        : this(text, glyph)
    {
        _label.SetThemeColor(Label.TextColorProperty, textToken + "L", textToken + "D");
        _glyph?.SetThemeColor(Label.TextColorProperty, textToken + "L", textToken + "D");
        _pill.SetThemeColor(VisualElement.BackgroundColorProperty, backgroundToken + "L", backgroundToken + "D");
    }

    // Mode-stable constants (Brass fill, InkOnBrass text) have no L/D pair.
    private Badge(string text, string? glyph, Color background, Color textColor)
        : this(text, glyph)
    {
        _label.TextColor = textColor;
        if (_glyph is not null) _glyph.TextColor = textColor;
        _pill.BackgroundColor = background;
    }

    // Theme-paired fill with a mode-stable text colour (OnLeather has no L/D pair).
    private Badge(string text, string backgroundToken, Color textColor)
        : this(text, (string?)null)
    {
        _label.TextColor = textColor;
        _pill.SetThemeColor(VisualElement.BackgroundColorProperty, backgroundToken + "L", backgroundToken + "D");
    }

    private Badge(string text, string? glyph)
    {
        _label = new Label
        {
            Text = text,
            FontSize = 11,
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center,
        };
        var row = new HorizontalStackLayout { Spacing = 4, Children = { _label } };
        if (glyph is not null)
        {
            _glyph = new Label
            {
                FontFamily = "Tabler",
                FontSize = 12,
                Text = glyph,
                VerticalOptions = LayoutOptions.Center,
            };
            AutomationProperties.SetIsInAccessibleTree(_glyph, false);
            row.Children.Insert(0, _glyph);
        }

        _pill = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(10) },
            Padding = new Thickness(8, 3),
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
            Content = row,
        };
        Content = _pill;
    }

    public static Badge Owned(string text = "Owned") => new(text, "OwnedBg", "OwnedTx");

    /// <summary>A text pill in the MissTag pair (red text on its pale tint, no solid red fill).</summary>
    public static Badge Missing(string text) => new(text, "MissTagBg", "MissTagTx");

    /// <summary>A brass-filled pill with ink text and a leading glyph (the wishlist button's look).</summary>
    public static Badge Brass(string text, string glyph) =>
        new(text, glyph, ThemeColors.Get("Brass"), ThemeColors.Get("InkOnBrass"));

    /// <summary>A leather-filled pill with parchment text (a missing-volume pill).</summary>
    public static Badge Leather(string text) => new(text, "Leather", ThemeColors.Get("OnLeather"));

    public string Text => _label.Text;
}
