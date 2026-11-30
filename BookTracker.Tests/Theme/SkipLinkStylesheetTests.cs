namespace BookTracker.Tests.Theme;

/// <summary>
/// The focused skip link sits over the espresso navbar, where an oxblood ring measures under 3:1.
/// site.css gives it a parchment box and insets the ring inside that box, so the ring only ever
/// borders parchment. <see cref="ThemeContrastTests"/> holds the two ratios this relies on.
/// </summary>
[Trait("Category", TestCategories.Unit)]
public class SkipLinkStylesheetTests
{
    [Fact]
    public void SkipLinkIsAParchmentBox()
    {
        Assert.Matches(@"(?m)^\.skip-link\s*\{[^}]*background: #FAF6EC;", Css());
    }

    [Fact]
    public void SkipLinkRingIsInsetInsideTheBox()
    {
        Assert.Matches(@"(?m)^\.skip-link:focus-visible\s*\{[^}]*outline-offset: -\d+px;", Css());
    }

    private static string Css()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BookTracker.slnx")))
        {
            dir = dir.Parent;
        }

        var root = dir?.FullName ?? throw new InvalidOperationException("BookTracker.slnx not found above the test output directory.");
        return File.ReadAllText(Path.Combine(root, "BookTracker.Web", "wwwroot", "css", "site.css"));
    }
}
