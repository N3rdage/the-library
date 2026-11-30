namespace BookTracker.Tests.Architecture;

/// <summary>
/// Brass (<c>Color.Secondary</c>, #B1833E) on parchment measures 3.15:1, so it cannot reach the
/// 4.5:1 threshold for text. Brass is for fills, borders and icons; text that would be brass is
/// faded ink (<c>mud-text-secondary</c>) or oxblood (<c>Color.Primary</c>). Decision: backlog #620.
/// </summary>
[Trait("Category", TestCategories.Unit)]
public class BrassTextTests
{
    [Fact]
    public void NoRazorFilePutsBrassOnText()
    {
        var root = RepoRoot();
        var offenders = Directory
            .EnumerateFiles(Path.Combine(root, "BookTracker.Web"), "*.razor", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(file => (Path: Path.GetRelativePath(root, file).Replace('\\', '/'), Razor: File.ReadAllText(file)))
            .SelectMany(file => RazorBrassText.Find(file.Razor).Select(hit => $"{file.Path}:{hit.Line} ({hit.Tag})"))
            .ToList();

        Assert.True(offenders.Count == 0,
            "Brass text on parchment is 3.15:1, under the 4.5:1 text threshold. Use Class=\"mud-text-secondary\" " +
            "(faded ink) or Color=\"Color.Primary\" instead; brass stays on fills, borders and icons:" +
            Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void MudTextWithSecondaryIsFlagged()
    {
        var hits = RazorBrassText.Find("<p>x</p>\n<MudText Typo=\"Typo.caption\" Color=\"Color.Secondary\">Hi</MudText>");

        Assert.Equal([(2, "MudText")], hits);
    }

    [Fact]
    public void MultiLineOutlinedButtonWithSecondaryIsFlagged()
    {
        const string razor = """
            <MudButton Variant="Variant.Outlined"
                       OnClick="@(() => Go())"
                       Color="@Color.Secondary">
                Go
            </MudButton>
            """;

        Assert.Equal([(1, "MudButton")], RazorBrassText.Find(razor));
    }

    [Fact]
    public void FilledChipWithSecondaryIsAllowed()
    {
        const string razor = """
            <MudChip T="string"
                     Variant="Variant.Filled"
                     Color="Color.Secondary">Tag</MudChip>
            """;

        Assert.Empty(RazorBrassText.Find(razor));
    }

    [Fact]
    public void MudIconWithSecondaryIsAllowed()
    {
        Assert.Empty(RazorBrassText.Find("<MudIcon Icon=\"@Icons.Material.Filled.Star\" Color=\"Color.Secondary\" />"));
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
