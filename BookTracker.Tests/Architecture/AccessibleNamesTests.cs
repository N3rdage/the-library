namespace BookTracker.Tests.Architecture;

/// <summary>
/// A screen reader announces an icon-only button by its accessible name (a
/// <c>title</c> alone does not count) and reads an <c>img</c> with no
/// <c>alt</c> out as its URL. Every Razor component must name both.
/// </summary>
[Trait("Category", TestCategories.Unit)]
public class AccessibleNamesTests
{
    [Fact]
    public void EveryIconButtonHasAnAriaLabelAndEveryImageHasAlt()
    {
        var root = RepoRoot();
        var offenders = Directory
            .EnumerateFiles(Path.Combine(root, "BookTracker.Web", "Components"), "*.razor", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .SelectMany(file => RazorAccessibleNames.FindOffenders(File.ReadAllText(file))
                .Select(o => $"{Path.GetRelativePath(root, file).Replace('\\', '/')}:{o.Line} <{o.Tag}>"))
            .ToList();

        Assert.True(offenders.Count == 0,
            "Icon buttons need an aria-label (a title does not count) and images need alt " +
            "(alt=\"\" for a decorative one):" + Environment.NewLine +
            string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void OneLineIconButtonWithoutAriaLabelIsFlagged()
    {
        var offenders = RazorAccessibleNames.FindOffenders("<MudIconButton Icon=\"@Icons.Material.Filled.Close\" />");

        Assert.Equal([(1, "MudIconButton")], offenders);
    }

    [Fact]
    public void TitleDoesNotCountAsAnAccessibleName()
    {
        var offenders = RazorAccessibleNames.FindOffenders("<MudIconButton Title=\"Remove\" title=\"Remove\" />");

        Assert.Single(offenders);
    }

    [Theory]
    [InlineData("<MudIconButton Icon=\"x\" aria-label=\"\" />")]
    [InlineData("<MudIconButton Icon=\"x\" aria-label=\"  \" />")]
    [InlineData("<MudIconButton Icon=\"x\" aria-label='' />")]
    public void EmptyAriaLabelIsFlagged(string razor)
    {
        Assert.Equal([(1, "MudIconButton")], RazorAccessibleNames.FindOffenders(razor));
    }

    [Fact]
    public void SingleQuotedAriaLabelPasses()
    {
        Assert.Empty(RazorAccessibleNames.FindOffenders("<MudIconButton Icon='x' aria-label='Remove' />"));
    }

    [Fact]
    public void SingleQuotedValueWithArrowAndAngleDoesNotEndTheElementEarly()
    {
        const string razor = "<MudIconButton OnClick='@(() => Go(1 > 0))' aria-label='Go' />";

        Assert.Empty(RazorAccessibleNames.FindOffenders(razor));
    }

    [Fact]
    public void MultiLineIconButtonWithAriaLabelPasses()
    {
        const string razor = """
            <MudIconButton Icon="@Icons.Material.Filled.Close"
                           title="Remove"
                           aria-label="Remove" />
            """;

        Assert.Empty(RazorAccessibleNames.FindOffenders(razor));
    }

    [Fact]
    public void MultiLineIconButtonWithoutAriaLabelReportsTheOpeningLine()
    {
        const string razor = """
            <div>
            <MudIconButton Icon="@Icons.Material.Filled.Close"
                           title="Remove" />
            </div>
            """;

        Assert.Equal([(2, "MudIconButton")], RazorAccessibleNames.FindOffenders(razor));
    }

    [Fact]
    public void InterpolatedAriaLabelPasses()
    {
        const string razor = "<MudIconButton Icon=\"x\" aria-label=\"@($\"Remove {copy.Title}\")\" />";

        Assert.Empty(RazorAccessibleNames.FindOffenders(razor));
    }

    [Fact]
    public void ApostropheInANestedStringDoesNotRunPastTheEndOfTheTag()
    {
        const string razor = """
            <MudIconButton Icon="x" aria-label="@($"Bob's")" />
            <MudIconButton Icon="x" />
            """;

        Assert.Equal([(2, "MudIconButton")], RazorAccessibleNames.FindOffenders(razor));
    }

    [Fact]
    public void ApostropheInADoubleQuotedValueIsLiteral()
    {
        const string razor = """
            <MudIconButton Icon="x" aria-label="Bob's" />
            <MudIconButton Icon="x" />
            """;

        Assert.Equal([(2, "MudIconButton")], RazorAccessibleNames.FindOffenders(razor));
    }

    [Fact]
    public void LambdaArrowInOnClickDoesNotEndTheElementEarly()
    {
        const string razor = """
            <MudIconButton Icon="x"
                           OnClick="@(() => Nudge(context, -1))"
                           aria-label="Move up" />
            """;

        Assert.Empty(RazorAccessibleNames.FindOffenders(razor));
    }

    [Fact]
    public void ToggleIconButtonWithoutAriaLabelIsFlagged()
    {
        var offenders = RazorAccessibleNames.FindOffenders("<MudToggleIconButton Toggled=\"@on\" />");

        Assert.Equal([(1, "MudToggleIconButton")], offenders);
    }

    [Theory]
    [InlineData("<img src=\"a.jpg\" alt=\"Cover\" />")]
    [InlineData("<img src=\"a.jpg\" alt=\"\" />")]
    [InlineData("<MudImage Src=\"a.jpg\" Alt=\"Cover\" />")]
    [InlineData("<MudImage Src=\"a.jpg\" alt=\"\" />")]
    public void ImagesWithAltPass(string razor)
    {
        Assert.Empty(RazorAccessibleNames.FindOffenders(razor));
    }

    [Theory]
    [InlineData("<img src=\"a.jpg\" />", "img")]
    [InlineData("<MudImage Src=\"a.jpg\" />", "MudImage")]
    public void ImagesWithoutAltAreFlagged(string razor, string tag)
    {
        Assert.Equal([(1, tag)], RazorAccessibleNames.FindOffenders(razor));
    }

    [Fact]
    public void TagNamesMatchExactly()
    {
        const string razor = "<imgfoo src=\"a\" /><MudImageList /><MudIconButtonGroup />";

        Assert.Empty(RazorAccessibleNames.FindOffenders(razor));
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
