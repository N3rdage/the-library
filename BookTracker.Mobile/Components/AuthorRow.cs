using BookTracker.Mobile.Theming;
using Microsoft.Maui.Controls.Shapes;

namespace BookTracker.Mobile.Components;

/// <summary>
/// An author in a list, on a card: a leather initials avatar, the name, "N books"
/// and a trailing chevron. <see cref="Tapped"/> fires on a tap anywhere on the row.
/// </summary>
public sealed class AuthorRow : ContentView
{
    public event EventHandler? Tapped;

    public AuthorRow(string name, int bookCount)
    {
        var initials = new Label
        {
            Text = InitialsOf(name),
            FontSize = 14,
            FontAttributes = FontAttributes.Bold,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        initials.SetThemeColor(Label.TextColorProperty, "OnLeather", "OnLeather");
        var avatar = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(20) },
            WidthRequest = 40,
            HeightRequest = 40,
            VerticalOptions = LayoutOptions.Center,
            Content = initials,
        };
        avatar.SetThemeColor(VisualElement.BackgroundColorProperty, "LeatherL", "LeatherD");
        AutomationProperties.SetIsInAccessibleTree(avatar, false);

        var nameLabel = new Label { Text = name, FontSize = 15, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.TailTruncation };
        nameLabel.SetThemeColor(Label.TextColorProperty, "TextL", "TextD");
        var countLabel = new Label { Text = bookCount == 1 ? "1 book" : $"{bookCount:N0} books", FontSize = 13 };
        countLabel.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");

        var chevron = new Label
        {
            FontFamily = "Tabler",
            FontSize = 18,
            Text = TablerIcons.ChevronRight,
            VerticalOptions = LayoutOptions.Center,
        };
        chevron.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
        AutomationProperties.SetIsInAccessibleTree(chevron, false);

        var layout = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 12,
        };
        layout.Add(avatar, 0, 0);
        layout.Add(new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { nameLabel, countLabel } }, 1, 0);
        layout.Add(chevron, 2, 0);

        var card = new Border
        {
            Style = (Style)Application.Current!.Resources["Card"],
            Padding = new Thickness(12, 10),
            MinimumHeightRequest = 56,
            Content = layout,
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Tapped?.Invoke(this, EventArgs.Empty);
        card.GestureRecognizers.Add(tap);
        Content = card;

        SemanticProperties.SetDescription(this, $"{name}, {countLabel.Text}");
    }

    // First letter of the first and last words, upper-cased; "?" for a blank name.
    private static string InitialsOf(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length switch
        {
            0 => "?",
            1 => char.ToUpperInvariant(words[0][0]).ToString(),
            _ => string.Concat(char.ToUpperInvariant(words[0][0]), char.ToUpperInvariant(words[^1][0])),
        };
    }
}
