using System.Text.RegularExpressions;

namespace BookTracker.Tests.Architecture;

/// <summary>
/// /bookshop is used one-handed in a shop, so its mode switch is a real tab
/// pattern, its changing statuses are announced, and its controls meet the
/// WCAG 2.2 target size (SC 2.5.8). The page is markup plus a script, so the
/// checks read the files.
/// </summary>
[Trait("Category", TestCategories.Unit)]
public class BookshopAccessibilityTests
{
    private static readonly string Root = RepoRoot();

    private static string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine([Root, .. parts]));

    private static string Tag(string razor, string id) =>
        Regex.Match(razor, $"<[a-z]+[^>]*\\bid=\"{id}\"[^>]*>", RegexOptions.Singleline).Value;

    [Fact]
    public void ModeSwitch_IsATablistWithWiredTabsAndPanels()
    {
        var razor = Read("BookTracker.Web", "Components", "Pages", "Bookshop", "Index.razor");

        Assert.Matches("role=\"tablist\"[^>]*aria-label=\"Bookshop mode\"", razor);
        foreach (var (tab, panel) in new[] { ("bookshop-tab-scan", "bookshop-mode-scan"), ("bookshop-tab-author", "bookshop-mode-author") })
        {
            var tabTag = Tag(razor, tab);
            Assert.Contains("role=\"tab\"", tabTag);
            Assert.Contains("aria-selected=", tabTag);
            Assert.Contains($"aria-controls=\"{panel}\"", tabTag);

            var panelTag = Tag(razor, panel);
            Assert.Contains("role=\"tabpanel\"", panelTag);
            Assert.Contains($"aria-labelledby=\"{tab}\"", panelTag);
        }
    }

    [Theory]
    [InlineData("bookshop-result")]
    [InlineData("bookshop-author-results")]
    [InlineData("bookshop-meta")]
    [InlineData("bookshop-toast-host")]
    public void ChangingRegions_AreLive(string id)
    {
        var razor = Read("BookTracker.Web", "Components", "Pages", "Bookshop", "Index.razor");

        Assert.Contains("aria-live=\"polite\"", Tag(razor, id));
    }

    [Fact]
    public void ScannerError_IsAnAlert()
    {
        var razor = Read("BookTracker.Web", "Components", "Pages", "Bookshop", "Index.razor");

        Assert.Contains("role=\"alert\"", Tag(razor, "bookshop-scanner-error"));
    }

    [Fact]
    public void Script_KeepsTabStateInSyncAndNamesItsLinks()
    {
        var js = Read("BookTracker.Web", "wwwroot", "js", "bookshop-page.js");

        Assert.Contains("'aria-selected'", js);
        Assert.Contains("tabIndex", js);
        Assert.Contains("'ArrowRight'", js);
        Assert.Equal(2, Regex.Matches(js, "aria-label=\"Open in app: \\$\\{esc\\(").Count);
    }

    [Fact]
    public void Stylesheet_HoldsBookshopTouchTargets()
    {
        var css = Read("BookTracker.Web", "wwwroot", "css", "site.css");

        Assert.Matches(@"\.bookshop \.btn[^{]*\{[^}]*min-height: 24px;[^}]*min-width: 24px;", css);
        Assert.Matches(@"\.bookshop #bookshop-tab-scan[^{]*#bookshop-scan-toggle\s*\{[^}]*min-height: 44px;", css);
        Assert.Contains("class=\"container-fluid px-2 bookshop\"",
            Read("BookTracker.Web", "Components", "Pages", "Bookshop", "Index.razor"));
    }

    [Fact]
    public void Stylesheet_FloorsEveryIconButtonAtTheMinimumTarget()
    {
        var css = Read("BookTracker.Web", "wwwroot", "css", "site.css");

        Assert.Matches(@"(?m)^\.mud-icon-button\s*\{[^}]*min-height: 24px;[^}]*min-width: 24px;", css);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BookTracker.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("BookTracker.slnx not found above the test output directory.");
    }
}
