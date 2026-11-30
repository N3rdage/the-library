namespace BookTracker.Tests.Architecture;

/// <summary>
/// A component's <c>.razor.css</c> rules reach the browser only through the scoped styles
/// bundle (<c>BookTracker.Web.styles.css</c>), which <c>App.razor</c> has to link. Without the
/// link the rules are compiled and never loaded, as the cover photo picker's were (backlog #664).
/// </summary>
[Trait("Category", TestCategories.Unit)]
public class ScopedStylesBundleTests
{
    private const string BundleLink = "<link rel=\"stylesheet\" href=\"@Assets[\"BookTracker.Web.styles.css\"]\" />";

    [Fact]
    public void AppLinksTheScopedStylesBundleWhenAComponentHasScopedStyles()
    {
        var web = Path.Combine(RepoRoot(), "BookTracker.Web");
        var scoped = Directory
            .EnumerateFiles(web, "*.razor.css", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(web, file))
            .ToList();

        if (scoped.Count == 0) return;

        var app = File.ReadAllText(Path.Combine(web, "Components", "App.razor"));
        Assert.True(app.Contains(BundleLink, StringComparison.Ordinal),
            $"{scoped.Count} .razor.css file(s) exist, but Components/App.razor does not link the scoped styles bundle. " +
            $"Add {BundleLink} to its <head>.");
    }

    private static bool IsBuildOutput(string web, string file)
    {
        var relative = Path.GetRelativePath(web, file).Replace('\\', '/');
        return relative.StartsWith("bin/", StringComparison.Ordinal) || relative.StartsWith("obj/", StringComparison.Ordinal);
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
