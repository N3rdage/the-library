using BookTracker.Mobile.Theming;
using Microsoft.Maui.Controls.Shapes;

namespace BookTracker.Mobile.Components;

/// <summary>
/// Header-right sync pill. Online: muted "synced {age}" with a refresh glyph that
/// spins while a sync runs. Offline: the miss-tag pair with a wifi-off glyph.
/// The page drives it through <see cref="Update"/> and opens the status sheet on
/// <see cref="Tapped"/>.
/// </summary>
public sealed class SyncChip : ContentView
{
    private const string SpinAnimation = "spin";

    private readonly Border _pill;
    private readonly Label _icon;
    private readonly Label _text;
    private bool _isSyncing;
    private bool _spinning;

    public event EventHandler? Tapped;

    public SyncChip()
    {
        _icon = new Label
        {
            FontFamily = "Tabler",
            FontSize = 14,
            VerticalOptions = LayoutOptions.Center,
        };
        _text = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center };

        _pill = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(14) },
            Padding = new Thickness(10, 6),
            VerticalOptions = LayoutOptions.Center,
            Content = new HorizontalStackLayout { Spacing = 6, Children = { _icon, _text } },
        };

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Tapped?.Invoke(this, EventArgs.Empty);

        // The outer grid is the 44 dp touch target; the pill inside is the visual.
        var target = new Grid { MinimumHeightRequest = 44, MinimumWidthRequest = 44, Children = { _pill } };
        target.GestureRecognizers.Add(tap);
        Content = target;

        Update(isOnline: true, isSyncing: false, ageText: "never");
    }

    public void Update(bool isOnline, bool isSyncing, string ageText)
    {
        _isSyncing = isSyncing;

        if (isOnline)
        {
            _pill.SetThemeColor(VisualElement.BackgroundColorProperty, "ChipBgL", "ChipBgD");
            _text.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
            _icon.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
            _icon.Text = TablerIcons.Refresh;
            _text.Text = isSyncing ? "syncing…" : $"synced {ageText}";
        }
        else
        {
            _pill.SetThemeColor(VisualElement.BackgroundColorProperty, "MissTagBgL", "MissTagBgD");
            _text.SetThemeColor(Label.TextColorProperty, "MissTagTxL", "MissTagTxD");
            _icon.SetThemeColor(Label.TextColorProperty, "MissTagTxL", "MissTagTxD");
            _icon.Text = TablerIcons.WifiOff;
            _text.Text = "offline";
        }

        SemanticProperties.SetDescription(this, $"Sync status: {_text.Text}. Opens sync and account.");
        UpdateSpin(isOnline && isSyncing);
    }

    private void UpdateSpin(bool spin)
    {
        if (spin && Motion.Enabled)
        {
            if (_spinning) return;
            _spinning = true;
            new Animation(v => _icon.Rotation = v, 0, 360)
                .Commit(_icon, SpinAnimation, length: 800, repeat: () => _isSyncing);
        }
        else if (_spinning || _icon.Rotation != 0)
        {
            _spinning = false;
            _icon.AbortAnimation(SpinAnimation);
            _icon.Rotation = 0;
        }
    }
}
