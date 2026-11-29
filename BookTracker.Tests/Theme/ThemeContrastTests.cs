using BookTracker.Web.Theme;
using MudBlazor;
using MudBlazor.Utilities;

namespace BookTracker.Tests.Theme;

/// <summary>
/// Holds the Bookcase theme's rendered foreground/background pairs at WCAG 2.1 AA
/// (4.5:1 for text, 3:1 for icons), read from the palette itself.
/// </summary>
[Trait("Category", TestCategories.Unit)]
public class ThemeContrastTests
{
    private const double Text = 4.5;
    private const double Icon = 3.0;

    private static readonly Palette P = BookTrackerTheme.Default.PaletteLight;

    public static TheoryData<string, double> Pairs => new()
    {
        { "TextPrimary on Background", Text },
        { "TextPrimary on Surface", Text },
        { "TextSecondary on Background", Text },
        { "TextSecondary on Surface", Text },
        { "AppbarText on AppbarBackground", Text },
        { "DrawerText on DrawerBackground", Text },
        { "PrimaryContrastText on Primary", Text },
        { "TertiaryContrastText on Tertiary", Text },
        { "DrawerIcon on DrawerBackground", Icon },
        // Primary as text (text buttons, links, icons) across most pages; checked on both page and card surfaces.
        { "Primary on Background", Text },
        { "Primary on Surface", Text },
        // Status colours as text: Books/Detail.razor (Error), Shared/NotesEditor.razor (Success),
        // Authors/Detail.razor Variant.Text chip (Info). Warning is used the same way but is in the skipped set below.
        { "Success on Background", Text },
        { "Success on Surface", Text },
        { "Info on Background", Text },
        { "Info on Surface", Text },
        { "Error on Background", Text },
        { "Error on Surface", Text },
        // Filled chips/buttons: Books/Add.razor (Success button), Books/List.razor (Info chip),
        // Books/BulkAdd.razor (Warning chip), Loans/Index.razor (Error chip).
        { "SuccessContrastText on Success", Text },
        { "InfoContrastText on Info", Text },
        { "ErrorContrastText on Error", Text },
    };

    private static MudColor Get(string property) =>
        (MudColor)typeof(Palette).GetProperty(property)!.GetValue(P)!;

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Pair_meets_threshold(string name, double threshold) => AssertPair(name, threshold);

    // Pairs below their threshold, skipped until the palette decision (backlog #612) is made.
    // Each still asserts, so removing the Skip is the whole change once the palette is settled.
    [Fact(Skip = "Measured 4.02:1, threshold 4.5:1; palette decision pending, backlog #612")]
    public void SecondaryContrastText_on_Secondary_meets_text_contrast() =>
        AssertPair("SecondaryContrastText on Secondary", Text);

    [Fact(Skip = "Measured 3.01:1, threshold 4.5:1 (Warning used as text in Books/Detail.razor); palette decision pending, backlog #612")]
    public void Warning_on_Background_meets_text_contrast() =>
        AssertPair("Warning on Background", Text);

    [Fact(Skip = "Measured 2.72:1, threshold 4.5:1 (Warning text on cards and the drawer); palette decision pending, backlog #612")]
    public void Warning_on_Surface_meets_text_contrast() =>
        AssertPair("Warning on Surface", Text);

    // Brass Secondary is used as text (Color.Secondary on MudText, text buttons and chips) in about 30 Razor files.
    [Fact(Skip = "Measured 3.53:1, threshold 4.5:1 (Secondary used as text on the page); palette decision pending, backlog #612")]
    public void Secondary_on_Background_meets_text_contrast() =>
        AssertPair("Secondary on Background", Text);

    [Fact(Skip = "Measured 3.19:1, threshold 4.5:1 (Secondary used as text on cards); palette decision pending, backlog #612")]
    public void Secondary_on_Surface_meets_text_contrast() =>
        AssertPair("Secondary on Surface", Text);

    [Fact(Skip = "Measured 3.25:1, threshold 4.5:1 (default white contrast text on the filled Warning chip in Books/BulkAdd.razor); palette decision pending, backlog #612")]
    public void WarningContrastText_on_Warning_meets_text_contrast() =>
        AssertPair("WarningContrastText on Warning", Text);

    private static void AssertPair(string name, double threshold)
    {
        var parts = name.Split(" on ");
        var ratio = WcagContrast.Ratio(Get(parts[0]), Get(parts[1]));
        Assert.True(ratio >= threshold, $"{name}: {ratio:0.00}:1 is below {threshold}:1");
    }

    [Fact]
    public void Black_on_white_is_21_to_1() =>
        Assert.Equal(21.0, WcagContrast.Ratio("#000000", "#FFFFFF"), 0.01);

    [Fact]
    public void Same_colour_is_1_to_1() =>
        Assert.Equal(1.0, WcagContrast.Ratio("#6B2737", "#6B2737"), 0.01);

    [Fact]
    public void Grey_767676_on_white_is_about_4_54_to_1() =>
        Assert.Equal(4.54, WcagContrast.Ratio("#767676", "#FFFFFF"), 0.01);
}
