namespace BookTracker.Tests.Architecture;

/// <summary>
/// A screen reader user navigates a page by its headings, so every routable
/// page has exactly one h1 and no level is skipped going down. The layout
/// renders no heading of its own; the page owns the h1.
/// </summary>
[Trait("Category", TestCategories.Unit)]
public class PageHeadingsTests
{
    // Pages whose heading outline is not written in their own markup.
    private static readonly Dictionary<string, string> Exceptions = new(StringComparer.Ordinal)
    {
        ["BookTracker.Web/Components/Pages/NotFound.razor"] =
            "renders Shared/NotFoundContent, which owns the h1",
        ["BookTracker.Web/Components/Pages/Manual/Document.razor"] =
            "renders a markdown document whose own top-level heading is the h1",
    };

    [Fact]
    public void EveryPageHasOneH1AndSkipsNoLevel()
    {
        var root = RepoRoot();
        var offenders = Directory
            .EnumerateFiles(Path.Combine(root, "BookTracker.Web", "Components", "Pages"), "*.razor", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(file => (Path: Path.GetRelativePath(root, file).Replace('\\', '/'), Razor: File.ReadAllText(file)))
            .Where(page => page.Razor.Contains("@page ", StringComparison.Ordinal)
                           && !Exceptions.ContainsKey(page.Path))
            .SelectMany(page => RazorHeadings.Problems(page.Razor).Select(problem => $"{page.Path}: {problem}"))
            .ToList();

        Assert.True(offenders.Count == 0,
            "Each page needs exactly one h1 and no skipped heading level (use HtmlTag=\"h2\" on a MudText " +
            "to keep its look and change the element):" + Environment.NewLine +
            string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void EveryException_NamesAnExistingPage()
    {
        var root = RepoRoot();

        Assert.All(Exceptions.Keys, path => Assert.True(File.Exists(Path.Combine(root, path)), path));
    }

    [Fact]
    public void PageWithoutAnH1IsFlagged()
    {
        Assert.Equal(["no h1"], RazorHeadings.Problems("<h2>Details</h2>"));
    }

    [Fact]
    public void PageWithTwoH1sIsFlagged()
    {
        const string razor = """
            <h1>One</h1>
            <MudText Typo="Typo.h1">Two</MudText>
            """;

        Assert.Equal(["line 2: a second h1"], RazorHeadings.Problems(razor));
    }

    [Fact]
    public void SkippedLevelIsFlagged()
    {
        const string razor = """
            <MudText Typo="Typo.h1">Title</MudText>
            <h3>Deep</h3>
            """;

        Assert.Equal(["line 2: h3 follows h1"], RazorHeadings.Problems(razor));
    }

    [Fact]
    public void HtmlTagOverrideIsHonoured()
    {
        const string razor = """
            <MudText Typo="Typo.h4" HtmlTag="h1">Title</MudText>
            <MudText Typo="Typo.h6" HtmlTag="h2">Section</MudText>
            <MudText Typo="Typo.h6"
                     HtmlTag="div">Not a heading</MudText>
            """;

        Assert.Empty(RazorHeadings.Problems(razor));
        Assert.Equal([(1, 1), (2, 2)], RazorHeadings.Find(razor));
    }

    [Fact]
    public void MudTextWithoutAHeadingTypoIsNotAHeading()
    {
        Assert.Equal([(1, 1)], RazorHeadings.Find("<MudText Typo=\"Typo.h1\">A</MudText><MudText Typo=\"Typo.body1\">B</MudText>"));
    }

    [Fact]
    public void GoingBackUpALevelIsAllowed()
    {
        const string razor = "<h1>A</h1><h2>B</h2><h3>C</h3><h2>D</h2>";

        Assert.Empty(RazorHeadings.Problems(razor));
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
