using BookTracker.Mobile.Theming;
using Microsoft.Maui.Controls.Shapes;

namespace BookTracker.Mobile.Components;

/// <summary>
/// A small pill tag. The colour pair is two theme-token prefixes (for example
/// "OwnedBg" / "OwnedTx" resolve to OwnedBgL/D and OwnedTxL/D); <see cref="Owned"/>
/// builds the Owned variant.
/// </summary>
public sealed class Badge : ContentView
{
    private readonly Label _label;

    public Badge(string text, string backgroundToken, string textToken)
    {
        _label = new Label { Text = text, FontSize = 11, FontAttributes = FontAttributes.Bold };
        _label.SetThemeColor(Label.TextColorProperty, textToken + "L", textToken + "D");

        var pill = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(10) },
            Padding = new Thickness(8, 3),
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
            Content = _label,
        };
        pill.SetThemeColor(VisualElement.BackgroundColorProperty, backgroundToken + "L", backgroundToken + "D");

        Content = pill;
    }

    public static Badge Owned() => new("Owned", "OwnedBg", "OwnedTx");

    public string Text => _label.Text;
}
