using BookTracker.Application.Series;
using BookTracker.Data.Models;
using BookTracker.Tools.SetImport;

namespace BookTracker.Tests;

// Unit tests for the set import tool's plan output and run.
[Trait("Category", TestCategories.Unit)]
public class PlanPrinterTests
{
    private static SeriesSpec Spec(int? expected = 5, SeriesType type = SeriesType.Series) =>
        new("Test Set", type, expected, null, null, BookFormat.Hardcover, BookCategory.Fiction, BookCondition.Good);

    private static VolumeSpec Vol(int n, string title) =>
        new(n, title, null, true, null, null, null, null, [], [], []);

    [Fact]
    public void Print_listsVolumesInOrderThenTotalsAndTheSeriesLine()
    {
        var set = new SetSpec(Spec(), [Vol(2, "Second"), Vol(1, "First")]);
        var plan = new SetImportPlan(null,
        [
            new SetImportVolumePlan(1, SetImportVolumeStatus.Add, null, null),
            new SetImportVolumePlan(2, SetImportVolumeStatus.Conflict, null, "two books"),
        ]);
        var output = new StringWriter();

        var conflict = PlanPrinter.Print(set, plan, output);

        var text = output.ToString();
        Assert.True(conflict);
        Assert.True(text.IndexOf("First", StringComparison.Ordinal) < text.IndexOf("Second", StringComparison.Ordinal));
        Assert.Contains("    1  add           First", text);
        Assert.Contains("(two books)", text);
        Assert.Contains("Will create series \"Test Set\" (Series, expected count 5).", text);
        Assert.Contains("https", text);
    }

    private static readonly Dictionary<int, int> Volumes = new() { [10] = 3, [11] = 4 };

    [Fact]
    public void PrintCoverRefusals_namesARefusalAndATransientFailure()
    {
        var output = new StringWriter();
        CoverRefusal[] rows =
        [
            new(10, CoverMirrorTarget.Edition, "https://x.test/a.jpg", CoverMirrorOutcome.PermanentRefusal, 1,
                new DateTime(2026, 1, 2, 3, 4, 0, DateTimeKind.Utc)),
            new(11, CoverMirrorTarget.Book, "https://x.test/b.jpg", CoverMirrorOutcome.TransientFailure, 3,
                new DateTime(2026, 5, 6, 7, 8, 0, DateTimeKind.Utc)),
        ];

        PlanPrinter.PrintCoverRefusals(rows, Volumes, output);

        var text = output.ToString();
        Assert.Contains("Cover addresses the mirror has not taken", text);
        Assert.Contains("  3  edition cover  https://x.test/a.jpg  refused", text);
        Assert.Contains("  4  book cover  https://x.test/b.jpg  failing, next try 2026-05-06 07:08Z after 3 attempt(s)", text);
    }

    [Fact]
    public void PrintCoverRefusals_withNoRows_printsNothing()
    {
        var output = new StringWriter();

        PlanPrinter.PrintCoverRefusals([], Volumes, output);

        Assert.Equal("", output.ToString());
    }

    [Fact]
    public void SeriesLine_neverLowersTheExpectedCount() =>
        Assert.Equal(
            "Uses existing series \"Test Set\" (Series, expected count 9).",
            PlanPrinter.SeriesLine(Spec(5), new ExistingSetSeries(1, "Test Set", SeriesType.Series, 9)));

    [Fact]
    public void SeriesLine_saysASeriesFileLeavesACollectionsCountAlone() =>
        Assert.Equal(
            "Uses existing series \"Test Set\" (Collection), which is a Collection, so the file's expected count is not used.",
            PlanPrinter.SeriesLine(Spec(5), new ExistingSetSeries(1, "Test Set", SeriesType.Collection, null)));

    [Fact]
    public void Written_namesWhatWasWritten() =>
        Assert.Equal(
            "Wrote: created series \"Test Set\"; added 2 volume(s) (1, 3); filled 0 placeholder(s).",
            SetImportRunner.Written("Test Set", new SetImportResult(7, true, null, [1, 3], [])));

    [Fact]
    public async Task Run_applyWithoutConnection_validatesThenFailsWritingNothing()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Tools", "example-set.json");
        var output = new StringWriter();
        var error = new StringWriter();

        var code = await SetImportRunner.RunAsync(["--file", path, "--apply"], output, error, null);

        Assert.Equal(2, code);
        Assert.Contains("valid (3 volumes)", output.ToString());
        Assert.DoesNotContain("Wrote:", output.ToString());
    }

    [Fact]
    public async Task Run_withoutFile_isBadArguments()
    {
        var code = await SetImportRunner.RunAsync([], new StringWriter(), new StringWriter(), null);

        Assert.Equal(2, code);
    }

    [Fact]
    public async Task Run_withProblems_reportsThemAndFailsBeforeNeedingAConnection()
    {
        var path = Path.Combine(Path.GetTempPath(), $"set-import-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, """{ "series": { "name": "S" }, "volumes": [] }""");
        try
        {
            var error = new StringWriter();

            var code = await SetImportRunner.RunAsync(["--file", path], new StringWriter(), error, null);

            Assert.Equal(1, code);
            Assert.Contains("at least one volume", error.ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Run_validFileWithoutConnection_validatesThenFailsCleanly()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Tools", "example-set.json");
        var output = new StringWriter();
        var error = new StringWriter();

        var code = await SetImportRunner.RunAsync(["--file", path], output, error, null);

        Assert.Equal(2, code);
        Assert.Contains("valid (3 volumes)", output.ToString());
        Assert.Contains("ConnectionStrings__DefaultConnection", error.ToString());
    }
}
