using System.Text.RegularExpressions;

namespace BookTracker.Tests.Architecture;

/// <summary>
/// The Blazor app can be served under a path base, and a link starting with <c>/</c> ignores
/// <c>&lt;base href&gt;</c>. Links and <c>NavigateTo</c> targets under <c>Components</c> are
/// therefore base-relative (<c>books</c>, <c>./</c>); only server-root targets (<c>/.auth/</c>,
/// <c>/api/</c>) stay absolute. <c>App.razor</c> owns the base, manifest and asset tags and is skipped.
/// </summary>
[Trait("Category", TestCategories.Unit)]
public class BlazorBaseRelativeLinksTests
{
    private static readonly Regex RootRelative = new(
        "(?:[Hh]ref=[\"'](?:@\\(\\$?\")?|NavigateTo\\(\\$?\")/(?!\\.auth/|api/)",
        RegexOptions.Compiled);

    [Fact]
    public void ComponentLinksAndNavigationAreBaseRelative()
    {
        var components = Path.Combine(RepoRoot(), "BookTracker.Web", "Components");
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(components, "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
                                 && Path.GetFileName(f) != "App.razor"))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (RootRelative.IsMatch(lines[i]))
                {
                    offenders.Add($"{Path.GetRelativePath(components, file).Replace('\\', '/')}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Root-relative links ignore <base href>; drop the leading '/' (use \"./\" for home):\n" + string.Join('\n', offenders));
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
