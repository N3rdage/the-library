using BookTracker.Mobile.Cache;
using BookTracker.Mobile.Cache.Presentation;
using BookTracker.Mobile.Components;
using BookTracker.Mobile.Theming;
using Microsoft.Maui.Layouts;

namespace BookTracker.Mobile.Pages;

public partial class SeriesGapsPage : ContentPage
{
    private readonly ICatalogCache _cache;

    public SeriesGapsPage(ICatalogCache cache)
    {
        InitializeComponent();
        _cache = cache;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _ = ((VisualElement)Content).InAsync(rise: 6); // tab cross-fade
        // Reload on every appearance. Under Shell this page is app-lifetime
        // (the singleton AppShell holds it), so a one-shot guard would leave
        // the gaps list stale after the catalog is refreshed on the Find tab.
        // GetSeriesGapsAsync is a single cached-table scan — cheap to re-run.
        await RefreshSyncChipAsync();
        await LoadGapsAsync();
    }

    private async void OnSyncChipTapped(object? sender, EventArgs e) =>
        await StatusSheetPage.OpenAsync(Navigation);

    // The chip reads the cache's own sync stamp and the platform's
    // connectivity, so this page needs nothing beyond ICatalogCache.
    private async Task RefreshSyncChipAsync()
    {
        try
        {
            var meta = await _cache.GetMetaAsync();
            Chip.Update(
                Connectivity.Current.NetworkAccess == NetworkAccess.Internet,
                isSyncing: false,
                SyncAgeFormatter.FormatAge(meta?.SyncedAt));
        }
        catch
        {
            // The chip keeps its last state; the status sheet shows the detail.
        }
    }

    private async Task LoadGapsAsync()
    {
        GapsLayout.Children.Clear();
        var spinner = new ActivityIndicator
        {
            IsRunning = true,
            HorizontalOptions = LayoutOptions.Center,
        };
        spinner.SetThemeColor(ActivityIndicator.ColorProperty, "LeatherL", "LeatherD");
        GapsLayout.Children.Add(spinner);

        IReadOnlyList<SeriesGap> gaps;
        try
        {
            gaps = await _cache.GetSeriesGapsAsync();
        }
        catch (Exception ex)
        {
            GapsLayout.Children.Clear();
            var error = new Label
            {
                Text = $"Couldn't load gaps: {ex.GetType().Name} — {ex.Message}",
                FontSize = 14,
                LineBreakMode = LineBreakMode.WordWrap,
            };
            error.SetThemeColor(Label.TextColorProperty, "MissTagTxL", "MissTagTxD");
            GapsLayout.Children.Add(error);
            return;
        }

        GapsLayout.Children.Clear();

        if (gaps.Count == 0)
        {
            // Empty-state surfaces both "no series at all" and "all
            // series you own are complete" with a single message —
            // both are good news.
            GapsLayout.Children.Add(new EmptyState { Text = "No gaps — you're complete" });
            return;
        }

        var summary = new Label
        {
            Text = gaps.Count == 1 ? "1 series with a gap" : $"{gaps.Count} series with gaps",
            FontSize = 13,
            FontAttributes = FontAttributes.Bold,
            Margin = new Thickness(0, 0, 0, 4),
        };
        summary.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");
        GapsLayout.Children.Add(summary);

        foreach (var gap in gaps)
        {
            GapsLayout.Children.Add(BuildGapCard(gap));
        }
    }

    private View BuildGapCard(SeriesGap gap)
    {
        var nameLabel = new Label
        {
            Text = gap.SeriesName,
            FontSize = 16,
            FontAttributes = FontAttributes.Bold,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        nameLabel.SetThemeColor(Label.TextColorProperty, "TextL", "TextD");

        var progressLabel = new Label
        {
            Text = $"{gap.OwnedCount} of {gap.ExpectedCount} owned",
            FontSize = 13,
        };
        progressLabel.SetThemeColor(Label.TextColorProperty, "TextMutedL", "TextMutedD");

        // Owned/expected as a bar, coloured by the GapProgress style.
        var bar = new ProgressBar
        {
            Style = (Style)Application.Current!.Resources["GapProgress"],
            Progress = gap.ExpectedCount > 0
                ? Math.Clamp((double)gap.OwnedCount / gap.ExpectedCount, 0, 1)
                : 0,
            Margin = new Thickness(0, 2, 0, 4),
        };

        var missingHeader = new Label
        {
            Text = "Missing",
            FontSize = 12,
            FontAttributes = FontAttributes.Bold,
        };
        missingHeader.SetThemeColor(Label.TextColorProperty, "BrassTextL", "BrassTextD");

        var pills = new FlexLayout { Wrap = FlexWrap.Wrap };
        foreach (var part in SeriesGapFormatter.MissingParts(gap.MissingOrders))
        {
            var pill = Badge.Leather(part);
            pill.Margin = new Thickness(0, 0, 6, 6);
            pills.Add(pill);
        }

        var stack = new VerticalStackLayout
        {
            Spacing = 4,
            Children = { nameLabel, progressLabel, bar, missingHeader, pills },
        };

        // Card style supplies the themed surface + border + 8 dp radius;
        // override padding to the gap card's 14,12 rung.
        return new Border
        {
            Style = (Style)Application.Current!.Resources["Card"],
            Padding = new Thickness(14, 12),
            Content = stack,
        };
    }
}
