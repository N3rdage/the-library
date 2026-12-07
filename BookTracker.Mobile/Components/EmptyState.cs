using BookTracker.Mobile.Theming;

namespace BookTracker.Mobile.Components;

/// <summary>A centred, muted glyph above one line of muted text.</summary>
public sealed class EmptyState : ContentView
{
    private readonly Label _glyph;
    private readonly Label _label;

    public EmptyState()
    {
        _glyph = new Label
        {
            FontFamily = "Tabler",
            FontSize = 30,
            Opacity = 0.5,
            Text = TablerIcons.Books,
            HorizontalOptions = LayoutOptions.Center,
        };
        _glyph.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
        AutomationProperties.SetIsInAccessibleTree(_glyph, false);

        _label = new Label
        {
            FontSize = 14,
            HorizontalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        _label.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");

        Content = new VerticalStackLayout
        {
            Spacing = 8,
            Padding = new Thickness(0, 24),
            HorizontalOptions = LayoutOptions.Center,
            Children = { _glyph, _label },
        };
    }

    public string Text
    {
        get => _label.Text;
        set => _label.Text = value;
    }

    public string Glyph
    {
        get => _glyph.Text;
        set => _glyph.Text = value;
    }
}
