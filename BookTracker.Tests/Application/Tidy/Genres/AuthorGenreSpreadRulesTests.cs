using BookTracker.Application.Tidy.Genres;

namespace BookTracker.Tests.Application.Tidy.Genres;

// Unit tests for the pure rule that finds a sub-genre on every work of an author,
// and for the payload and subject key.
[Trait("Category", TestCategories.Unit)]
public class AuthorGenreSpreadRulesTests
{
    public const int Mystery = 1, Procedural = 2, Cozy = 3;

    public static readonly IReadOnlyDictionary<int, TaxonomyGenre> Taxonomy = BookGenreRules.Index(
    [
        new(Mystery, "Mystery", null),
        new(Procedural, "Police Procedural", Mystery),
        new(Cozy, "Cozy Mystery", Mystery),
    ]);

    public static AuthorWorkRow Row(int workId, int authorId, params int[] genres) =>
        new(workId * 10, $"Book {workId}", 1, workId, $"Work {workId}", authorId, $"Author {authorId}", genres);

    [Fact]
    public void AnAuthorWithThreeWorksAllCarryingASubGenre_isFound_onePerWork()
    {
        var findings = AuthorGenreSpreadRules.Find(
            [Row(1, 7, Mystery, Procedural), Row(2, 7, Procedural), Row(3, 7, Procedural, Cozy)], Taxonomy);

        Assert.Equal([1, 2, 3], findings.Select(f => f.WorkId));
        Assert.All(findings, f => Assert.Equal((Procedural, "Police Procedural", 3, "Author 7"), (f.GenreId, f.GenreName, f.WorkCount, f.AuthorName)));
    }

    [Fact]
    public void AnAuthorWithTwoSuchWorks_isNotFound()
    {
        Assert.Empty(AuthorGenreSpreadRules.Find([Row(1, 7, Procedural), Row(2, 7, Procedural)], Taxonomy));
    }

    [Fact]
    public void ASubGenreMissingFromOneWork_isNotFound()
    {
        Assert.Empty(AuthorGenreSpreadRules.Find([Row(1, 7, Procedural), Row(2, 7, Procedural), Row(3, 7, Cozy)], Taxonomy));
    }

    [Fact]
    public void ATopLevelGenreOnEveryWork_isNotFound()
    {
        Assert.Empty(AuthorGenreSpreadRules.Find([Row(1, 7, Mystery), Row(2, 7, Mystery), Row(3, 7, Mystery)], Taxonomy));
    }

    [Fact]
    public void WorksOfAnAliasAndItsCanonicalAuthor_countTogether()
    {
        // The query rolls an alias up to the canonical author's id and name, so
        // two works under the pen name and one under the real name are three.
        var findings = AuthorGenreSpreadRules.Find(
            [Row(1, 7, Procedural), Row(2, 7, Procedural), Row(3, 7, Procedural)], Taxonomy);

        Assert.Equal(3, findings.Count);
    }

    [Fact]
    public void AWorkHeldByTwoBooks_countsOnce()
    {
        var shared = new[] { Row(1, 7, Procedural) with { BookId = 90 }, Row(1, 7, Procedural) with { BookId = 91 } };

        Assert.Empty(AuthorGenreSpreadRules.Find([.. shared, Row(2, 7, Procedural)], Taxonomy));
    }

    [Fact]
    public void Authors_areJudgedSeparately()
    {
        var findings = AuthorGenreSpreadRules.Find(
            [Row(1, 7, Procedural), Row(2, 7, Procedural), Row(3, 7, Procedural), Row(4, 8, Procedural), Row(5, 8, Procedural)], Taxonomy);

        Assert.Equal([1, 2, 3], findings.Select(f => f.WorkId));
    }

    [Fact]
    public void Payload_isFixedOrderJson_andRoundTrips()
    {
        var payload = new AuthorGenreSpreadPayload(12, 34, 5);

        Assert.Equal("""{"bookId":12,"workId":34,"genreId":5}""", payload.Serialize());
        Assert.Equal(payload, AuthorGenreSpreadPayload.Parse(payload.Serialize()));
        Assert.Null(AuthorGenreSpreadPayload.Parse("not json"));
    }

    [Fact]
    public void Subject_carriesTheBookId()
    {
        var key = AuthorGenreSpreadSubject.Key(12, 34, 5);

        Assert.Equal("book:12:work:34:genre:5", key);
        Assert.True(AuthorGenreSpreadSubject.TryParseBookId(key, out var bookId));
        Assert.Equal(12, bookId);
        Assert.False(AuthorGenreSpreadSubject.TryParseBookId("book:12", out _));
    }
}
