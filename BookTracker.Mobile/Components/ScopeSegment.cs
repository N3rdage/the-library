using BookTracker.Mobile.Theming;
using Microsoft.Maui.Controls.Shapes;

namespace BookTracker.Mobile.Components;

/// <summary>
/// Segmented control over a list of labels: Surface container with a brass
/// border, the active segment filled leather. Each segment is at least 44 dp
/// tall. <see cref="SelectionChanged"/> fires on a user tap that changes the
/// selection; setting <see cref="SelectedIndex"/> from code does not raise it.
/// </summary>
public sealed class ScopeSegment : ContentView
{
    private readonly Grid _grid = new() { ColumnSpacing = 2 };
    private readonly List<(Border Cell, Label Text)> _cells = [];
    private int _selectedIndex;

    public event EventHandler? SelectionChanged;

    public ScopeSegment()
    {
        var frame = new Border
        {
            Stroke = ThemeColors.Get("Brass"),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8) },
            Padding = new Thickness(2),
            Content = _grid,
        };
        frame.SetThemeColor(VisualElement.BackgroundColorProperty, "SurfaceL", "SurfaceD");
        Content = frame;
    }

    public IReadOnlyList<string> Labels
    {
        get => _cells.Select(c => c.Text.Text).ToList();
        set
        {
            _grid.Children.Clear();
            _grid.ColumnDefinitions.Clear();
            _cells.Clear();

            for (var i = 0; i < value.Count; i++)
            {
                var index = i;
                var text = new Label
                {
                    Text = value[i],
                    FontFamily = "OpenSansRegular",
                    FontSize = 13,
                    HorizontalTextAlignment = TextAlignment.Center,
                    VerticalTextAlignment = TextAlignment.Center,
                };
                var cell = new Border
                {
                    StrokeThickness = 0,
                    StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(6) },
                    MinimumHeightRequest = 44,
                    Content = text,
                };
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) => Select(index, raise: true);
                cell.GestureRecognizers.Add(tap);

                _grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                _grid.Add(cell, i, 0);
                _cells.Add((cell, text));
            }

            _selectedIndex = Math.Clamp(_selectedIndex, 0, Math.Max(0, value.Count - 1));
            Apply();
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set => Select(value, raise: false);
    }

    private void Select(int index, bool raise)
    {
        if (index < 0 || index >= _cells.Count || index == _selectedIndex) return;
        _selectedIndex = index;
        Apply();
        if (raise) SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Apply()
    {
        for (var i = 0; i < _cells.Count; i++)
        {
            var (cell, text) = _cells[i];
            var active = i == _selectedIndex;
            if (active)
            {
                cell.SetThemeColor(VisualElement.BackgroundColorProperty, "LeatherL", "LeatherD");
                var onLeather = ThemeColors.Get("OnLeather");
                text.SetAppThemeColor(Label.TextColorProperty, onLeather, onLeather);
                text.FontFamily = "OpenSansSemibold";
            }
            else
            {
                cell.SetAppThemeColor(VisualElement.BackgroundColorProperty, Colors.Transparent, Colors.Transparent);
                text.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
                text.FontFamily = "OpenSansRegular";
            }
            SemanticProperties.SetDescription(cell, active ? $"{text.Text}, selected" : text.Text);
        }
    }
}
