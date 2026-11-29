using BookTracker.Application.Tidy.Genres;

namespace BookTracker.Tests.Application.Tidy.Genres;

// Unit tests for the pure genre tidy-up rules and the proposal payload.
[Trait("Category", TestCategories.Unit)]
public class BookGenreRulesTests
{
    public const int Fantasy = 1, HighFantasy = 2, Grimdark = 3, History = 4, AncientHistory = 5, Poetry = 6, Custom = 7;

    // Fantasy > High Fantasy > Grimdark (a grandchild, for the test), History >
    // Ancient History, Poetry (neither category), Custom (a root added by hand).
    public static readonly IReadOnlyDictionary<int, TaxonomyGenre> Taxonomy = BookGenreRules.Index(
    [
        new(Fantasy, "Fantasy", null),
        new(HighFantasy, "High (Epic) Fantasy", Fantasy),
        new(Grimdark, "Grimdark", HighFantasy),
        new(History, "History", null),
        new(AncientHistory, "Ancient History", History),
        new(Poetry, "Poetry", null),
        new(Custom, "Cyber Cooking", null),
    ]);

    private static WorkGenres Work(int id, params int[] genres) => new(id, genres);

    private static IReadOnlyList<BookGenreIssue> Check(bool nonFiction, params WorkGenres[] works) =>
        BookGenreRules.Check(nonFiction, works, Taxonomy);

    [Fact]
    public void NoGenreOnAnyWork_isFlagged()
    {
        var issues = Check(false, Work(1), Work(2));

        Assert.Equal([new BookGenreIssue(BookGenreIssueKind.NoGenre)], issues);
    }

    [Fact]
    public void AGenreOnOneOfSeveralWorks_isNotNoGenre()
    {
        Assert.Empty(Check(false, Work(1), Work(2, Fantasy)));
    }

    [Fact]
    public void ParentAlongsideChild_isFlagged_naming_theParent()
    {
        var issues = Check(false, Work(1, Fantasy, HighFantasy));

        Assert.Equal([new BookGenreIssue(BookGenreIssueKind.AncestorAlongsideDescendant, 1, Fantasy)], issues);
    }

    [Fact]
    public void GrandparentAlongsideGrandchild_isFlagged_evenWithTheParentAbsent()
    {
        Assert.Equal([Fantasy], BookGenreRules.RedundantAncestors([Fantasy, Grimdark], Taxonomy));
    }

    [Fact]
    public void ChainOfAncestors_allButTheDeepestAreRedundant()
    {
        Assert.Equal([Fantasy, HighFantasy], BookGenreRules.RedundantAncestors([Grimdark, HighFantasy, Fantasy], Taxonomy));
    }

    [Fact]
    public void ChildOnlyAcrossDifferentWorks_isNotRedundant()
    {
        Assert.Empty(Check(false, Work(1, Fantasy), Work(2, HighFantasy)));
    }

    [Fact]
    public void FictionGenreOnANonFictionBook_isFlagged()
    {
        var issues = Check(true, Work(1, History, HighFantasy));

        Assert.Equal([new BookGenreIssue(BookGenreIssueKind.WrongCategory, 1, HighFantasy)], issues);
    }

    [Fact]
    public void NonFictionGenreOnAFictionBook_isFlagged()
    {
        var issues = Check(false, Work(1, AncientHistory));

        Assert.Equal([new BookGenreIssue(BookGenreIssueKind.WrongCategory, 1, AncientHistory)], issues);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PoetryAndUnclassifiedRoots_neverFlagAsTheWrongCategory(bool nonFiction)
    {
        Assert.Empty(Check(nonFiction, Work(1, Poetry, Custom)));
    }

    [Fact]
    public void GenresThatMatchTheBook_raiseNothing()
    {
        Assert.Empty(Check(true, Work(1, AncientHistory)));
        Assert.Empty(Check(false, Work(1, Grimdark)));
    }

    [Fact]
    public void IsNonFiction_usesTheRootOfTheTree()
    {
        Assert.True(BookGenreRules.IsNonFiction(AncientHistory, Taxonomy));
        Assert.False(BookGenreRules.IsNonFiction(Grimdark, Taxonomy));
        Assert.Null(BookGenreRules.IsNonFiction(Poetry, Taxonomy));
        Assert.Null(BookGenreRules.IsNonFiction(999, Taxonomy));
    }

    [Fact]
    public void ACycleInTheTaxonomy_doesNotLoop()
    {
        var cyclic = BookGenreRules.Index([new(1, "A", 2), new(2, "B", 1)]);

        Assert.Equal([1, 2], BookGenreRules.RedundantAncestors([1, 2], cyclic));
        Assert.Null(BookGenreRules.IsNonFiction(1, cyclic));
    }

    [Fact]
    public void EveryStartingRoot_isClassifiedOrDeliberatelyNeutral()
    {
        string[] roots =
        [
            "Fantasy", "Romance", "Mystery", "Science Fiction", "Historical Fiction", "Horror", "Thriller",
            "Adventure", "Literary Fiction", "Coming-of-Age", "Satire", "Dystopian", "Utopian",
            "Magical Realism", "Biographical Fiction", "Western", "Reference", "Poetry", "Art",
            "Religion & Spirituality", "History", "Biography", "Science", "Psychology & Self-help",
            "Travel Writing", "Politics & Current Affairs", "Media Studies", "Performing Arts",
        ];
        var taxonomy = BookGenreRules.Index(roots.Select((name, i) => new TaxonomyGenre(i + 1, name, null)));

        var neutral = taxonomy.Values.Where(g => BookGenreRules.IsNonFiction(g.Id, taxonomy) is null).Select(g => g.Name);

        Assert.Equal(["Performing Arts", "Poetry"], neutral.Order());
    }

    // ─── Payload ──────────────────────────────────────────────────────

    [Fact]
    public void Payload_isCompact_sortedAndCamelCase()
    {
        var json = BookGenresPayload.Serialize(
        [
            new BookGenresWorkPayload(9, [5, 2, 5]),
            new BookGenresWorkPayload(3, [7]),
        ]);

        Assert.Equal("""{"works":[{"workId":3,"genreIds":[7]},{"workId":9,"genreIds":[2,5]}]}""", json);
    }

    [Fact]
    public void Payload_roundTrips_andRejectsGarbage()
    {
        var parsed = BookGenresPayload.Parse("""{"works":[{"workId":3,"genreIds":[7]}]}""");

        Assert.Equal(3, Assert.Single(parsed!.Works).WorkId);
        Assert.Null(BookGenresPayload.Parse("not json"));
        Assert.Null(BookGenresPayload.Parse("""{"genreIds":[4]}"""));
    }
}
