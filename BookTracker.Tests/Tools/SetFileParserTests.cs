using BookTracker.Data.Models;
using BookTracker.Tools.SetImport;

namespace BookTracker.Tests;

// Unit tests for the set import tool's file validation (see its README).
[Trait("Category", TestCategories.Unit)]
public class SetFileParserTests
{
    private const string Series = """{ "name": "Test Set", "expectedCount": 5 }""";
    private const string Person = """{ "name": "Pat Writer" }""";

    private static string Volume(string extra = "", int number = 1) =>
        $$"""{ "volume": {{number}}, "title": "Title {{number}}", "owned": true, "contributors": [{{Person}}] {{extra}} }""";

    private static string Doc(string volumes, string series = Series) =>
        $$"""{ "series": {{series}}, "volumes": [{{volumes}}] }""";

    private static SetParseResult Parse(string volumes, string series = Series) =>
        SetFileParser.Parse(Doc(volumes, series));

    private static void AssertProblem(SetParseResult result, string expected)
    {
        Assert.False(result.IsValid);
        Assert.Contains(result.Problems, p => p.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void ExampleFile_validatesClean()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Tools", "example-set.json");
        if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "example-set.json");

        var result = SetFileParser.ParseFile(path);

        Assert.Empty(result.Problems);
        Assert.True(result.IsValid);
        Assert.Equal(3, result.Set!.Volumes.Count);
        Assert.Equal("9780000000002", result.Set.Volumes[0].Isbn);
        Assert.Equal(BookCondition.VeryGood, result.Set.Series.Condition);
        Assert.Equal(AuthorRole.Illustrator, result.Set.Volumes[0].Contributors[1].Role);
    }

    [Fact]
    public void MinimalFile_appliesTheDefaults()
    {
        var result = Parse(Volume());

        Assert.Empty(result.Problems);
        var series = result.Set!.Series;
        Assert.Equal(SeriesType.Series, series.Type);
        Assert.Equal(BookFormat.Hardcover, series.Format);
        Assert.Equal(BookCategory.Fiction, series.Category);
        Assert.Equal(BookCondition.Good, series.Condition);
        Assert.Equal(AuthorRole.Author, result.Set.Volumes[0].Contributors[0].Role);
    }

    [Fact]
    public void BadRole_namesTheVolumeAndField()
    {
        var result = Parse(Volume().Replace(Person, """{ "name": "A" }, { "name": "B", "role": "Artist" }"""), Series);

        AssertProblem(result, "volume 1: contributors[1].role: \"Artist\" is not a role");
    }

    [Theory]
    [InlineData("""{ "name": "S", "expectedCount": 3, "format": "hardcover" }""", "series: format:")]
    [InlineData("""{ "name": "S", "expectedCount": 3, "format": 1 }""", "format")]
    [InlineData("""{ "name": "S", "expectedCount": 3, "category": "Poetry" }""", "series: category:")]
    [InlineData("""{ "name": "S", "expectedCount": 3, "condition": "Mint" }""", "series: condition:")]
    [InlineData("""{ "name": "S", "type": "Saga", "expectedCount": 3 }""", "series: type:")]
    public void BadSeriesEnum_isRejected(string series, string expected) =>
        AssertProblem(Parse(Volume(), series), expected);

    [Fact]
    public void BadVolumeCondition_isRejected() =>
        AssertProblem(Parse(Volume(""", "condition": "Mint" """)), "volume 1: condition:");

    [Fact]
    public void UnknownProperty_isAnError()
    {
        AssertProblem(Parse(Volume(""", "titel": "x" """)), "titel");
        AssertProblem(Parse(Volume(), """{ "name": "S", "expectedCount": 3, "colour": "red" }"""), "colour");
    }

    [Fact]
    public void PropertyNames_areCaseSensitive() =>
        Assert.False(SetFileParser.Parse(Doc(Volume()).Replace("\"title\"", "\"Title\"")).IsValid);

    [Fact]
    public void NotJson_isAProblemNotAnException()
    {
        var result = SetFileParser.Parse("{ nope");

        Assert.False(result.IsValid);
        Assert.Single(result.Problems);
    }

    [Fact]
    public void WrongJsonType_namesThePath()
    {
        var result = Parse(Volume().Replace("\"owned\": true", "\"owned\": \"yes\""));

        Assert.False(result.IsValid);
        Assert.Contains(result.Problems, p => p.Contains("volumes[0].owned"));
    }

    [Fact]
    public void DuplicateVolumeNumber_isRejected() =>
        AssertProblem(Parse(Volume() + "," + Volume()), "volume 1: volume: 1 appears more than once");

    [Fact]
    public void VolumeBelowOne_isRejected() =>
        AssertProblem(Parse(Volume(number: 0)), "volume 0: volume:");

    [Fact]
    public void VolumeAboveExpectedCount_isRejectedForASeriesOnly()
    {
        AssertProblem(Parse(Volume(number: 6)), "volume 6: volume: 6 is above the series' expectedCount of 5");

        var collection = Parse(Volume(number: 6), """{ "name": "S", "type": "Collection" }""");
        Assert.Empty(collection.Problems);
        Assert.Empty(collection.Warnings);
    }

    [Fact]
    public void CollectionWithExpectedCount_isValidWithAWarning()
    {
        var result = Parse(Volume(), """{ "name": "S", "type": "Collection", "expectedCount": 4 }""");

        Assert.True(result.IsValid);
        Assert.Null(result.Set!.Series.ExpectedCount);
        Assert.Contains(result.Warnings, w => w.StartsWith("series: expectedCount: 4 is not used", StringComparison.Ordinal));
    }

    [Fact]
    public void SeriesTypeWithoutExpectedCount_isRejected() =>
        AssertProblem(Parse(Volume(), """{ "name": "S" }"""), "series: expectedCount: is required when type is Series");

    [Fact]
    public void NoVolumes_isRejected() =>
        AssertProblem(SetFileParser.Parse($$"""{ "series": {{Series}}, "volumes": [] }"""), "at least one volume");

    [Fact]
    public void MissingSeries_isRejected() =>
        AssertProblem(SetFileParser.Parse("""{ "volumes": [] }"""), "series: is required");

    [Fact]
    public void BlankTitlesAndNames_areRejected()
    {
        var result = Parse(
            """{ "volume": 1, "title": "  ", "owned": true, "contributors": [{ "name": "" }] }""",
            """{ "name": " ", "expectedCount": 3 }""");

        AssertProblem(result, "series: name:");
        AssertProblem(result, "volume 1: title:");
        AssertProblem(result, "volume 1: contributors[0].name:");
    }

    [Fact]
    public void OverlongStrings_areRejected()
    {
        var long300 = new string('x', Book.TitleMaxLength + 1);
        var result = Parse(Volume().Replace("Title 1", long300));

        AssertProblem(result, "volume 1: title:");
    }

    [Fact]
    public void MissingOwned_isRejected() =>
        AssertProblem(Parse("""{ "volume": 1, "title": "T", "contributors": [{ "name": "A" }] }"""), "volume 1: owned: is required");

    [Fact]
    public void VolumeWithNoContributorsAndNoWorks_isRejected() =>
        AssertProblem(Parse("""{ "volume": 1, "title": "T", "owned": true }"""), "volume 1: contributors: at least one is required");

    [Fact]
    public void VolumeWithoutContributors_isFineWhenEveryWorkHasItsOwn()
    {
        var result = Parse("""
            { "volume": 1, "title": "T", "owned": true, "works": [
              { "title": "W1", "contributors": [{ "name": "A" }] },
              { "title": "W2", "contributors": [{ "name": "B", "role": "Illustrator" }] } ] }
            """);

        Assert.Empty(result.Problems);
        Assert.Equal("B", result.Set!.Volumes[0].Works[1].Contributors[0].Name);
    }

    [Fact]
    public void VolumeWithoutContributors_isRejectedWhenAWorkHasNone() =>
        AssertProblem(Parse("""
            { "volume": 1, "title": "T", "owned": true, "works": [
              { "title": "W1", "contributors": [{ "name": "A" }] },
              { "title": "W2" } ] }
            """), "volume 1: works[1].contributors:");

    [Fact]
    public void WorkInheritsTheVolumesContributors()
    {
        var result = Parse(Volume(""", "works": [{ "title": "W" }] """));

        Assert.Empty(result.Problems);
        Assert.Equal("Pat Writer", result.Set!.Volumes[0].Works[0].Contributors[0].Name);
    }

    [Theory]
    [InlineData("978-0-00-000000-2", "9780000000002")]
    [InlineData("0-306-40615-2", "0306406152")]
    [InlineData("0 8044 2957 x", "080442957X")]
    public void ValidIsbn_isNormalised(string isbn, string expected)
    {
        var result = Parse(Volume($$""", "isbn": "{{isbn}}" """));

        Assert.Empty(result.Problems);
        Assert.Equal(expected, result.Set!.Volumes[0].Isbn);
    }

    [Theory]
    [InlineData("978-0-00-000000-3")]
    [InlineData("0-306-40615-3")]
    [InlineData("12345")]
    [InlineData("97800000000AB")]
    public void BadIsbn_isRejected(string isbn) =>
        AssertProblem(Parse(Volume($$""", "isbn": "{{isbn}}" """)), "volume 1: isbn:");

    [Fact]
    public void SameIsbnOnTwoVolumes_isRejected() =>
        AssertProblem(
            Parse(Volume(""", "isbn": "9780000000002" """) + "," + Volume(""", "isbn": "978-0-00-000000-2" """, 2)),
            "volume 2: isbn:");

    [Fact]
    public void Isbn10AndItsIsbn13OnTwoVolumes_isRejected() =>
        AssertProblem(
            Parse(Volume(""", "isbn": "0-306-40615-2" """) + "," + Volume(""", "isbn": "9780306406157" """, 2)),
            "volume 2: isbn:");

    [Theory]
    [InlineData("http://covers.example.org/1.jpg")]
    [InlineData("covers/1.jpg")]
    [InlineData("ftp://covers.example.org/1.jpg")]
    public void NonHttpsCover_isRejected(string url) =>
        AssertProblem(Parse(Volume($$""", "coverUrl": "{{url}}" """)), "volume 1: coverUrl:");

    [Fact]
    public void HttpsCover_isAccepted() =>
        Assert.Empty(Parse(Volume(""", "coverUrl": "https://covers.example.org/1.jpg" """)).Problems);

    [Theory]
    [InlineData("2021")]
    [InlineData("2021-03")]
    [InlineData("2020-02-29")]
    public void GoodPublishedDate_isAccepted(string date) =>
        Assert.Empty(Parse(Volume($$""", "published": "{{date}}" """)).Problems);

    [Theory]
    [InlineData("21")]
    [InlineData("2021-13")]
    [InlineData("2021-02-29")]
    [InlineData("2021-04-31")]
    [InlineData("March 2021")]
    [InlineData("0000")]
    public void BadPublishedDate_isRejected(string date) =>
        AssertProblem(Parse(Volume($$""", "published": "{{date}}" """)), "volume 1: published:");

    [Fact]
    public void EveryProblemIsReported()
    {
        var result = Parse(
            Volume(""", "isbn": "123" """) + ","
            + Volume(""", "coverUrl": "http://x.example/1.jpg", "published": "2021-13" """, 2) + ","
            + Volume(number: 2) + ","
            + """{ "volume": 4, "title": "T", "owned": true }""",
            """{ "name": "S", "expectedCount": 3, "format": "Folio" }""");

        Assert.False(result.IsValid);
        AssertProblem(result, "series: format:");
        AssertProblem(result, "volume 1: isbn:");
        AssertProblem(result, "volume 2: coverUrl:");
        AssertProblem(result, "volume 2: published:");
        AssertProblem(result, "volume 2: volume: 2 appears more than once");
        AssertProblem(result, "volume 4: volume: 4 is above");
        AssertProblem(result, "volume 4: contributors:");
        Assert.True(result.Problems.Count >= 7);
    }

    [Fact]
    public void NotesLines_areKeptAsGiven()
    {
        var result = Parse(Volume(""", "notes": ["a: b (1-2)", "", "c"] """));

        Assert.Equal(["a: b (1-2)", "", "c"], result.Set!.Volumes[0].Notes);
    }
}
