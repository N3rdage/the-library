using BookTracker.Application.Genres;
using BookTracker.Application.Tidy.Genres;

namespace BookTracker.Tests.Application.Tidy.Genres;

// Unit tests for the genre-name rules behind the GenreMerge and GenreRename kinds.
[Trait("Category", TestCategories.Unit)]
public class GenreNameRulesTests
{
    private static GenreListItem G(int id, string name, int works = 0, int? parent = null) =>
        new(id, name, parent, works, 0);

    [Theory]
    [InlineData("Short Story", "Short Stories", GenreNameMatch.SameName)]
    [InlineData("Coming-of-Age", "coming of age", GenreNameMatch.SameName)]
    [InlineData("Religion & Spirituality", "Religion and Spirituality", GenreNameMatch.SameName)]
    [InlineData("  Sci  Fi ", "SCI-FI", GenreNameMatch.SameName)]
    [InlineData("Mysteries", "Mystery", GenreNameMatch.SameName)]
    [InlineData("Classes", "Class", GenreNameMatch.SameName)]
    [InlineData("Biography", "Biographe", GenreNameMatch.OneCharacterApart)]
    [InlineData("Horrors", "Horror", GenreNameMatch.SameName)]
    [InlineData("Fantasy", "Fantasia", GenreNameMatch.None)]
    [InlineData("Poetry", "Poems", GenreNameMatch.None)]
    [InlineData("Western", "Eastern", GenreNameMatch.None)]
    [InlineData("Fantasy", "History", GenreNameMatch.None)]
    [InlineData("!!", "??", GenreNameMatch.None)]
    public void Match_appliesTheDocumentedRule(string a, string b, GenreNameMatch expected) =>
        Assert.Equal(expected, GenreNameRules.Match(a, b));

    [Fact]
    public void FindMerges_fewerWorksMergeIntoMore_tieSendsHigherIdIntoLower()
    {
        var merges = GenreNameRules.FindMerges(
        [
            G(1, "Short Story", works: 5), G(2, "Short Stories", works: 2),
            G(3, "Thriller", works: 1), G(4, "Thrillers", works: 1),
        ]);

        Assert.Equal([(2, 1), (4, 3)], merges.Select(m => (m.Source.Id, m.Target.Id)));
    }

    [Fact]
    public void FindMerges_neverPairsAGenreWithItsAncestorOrDescendant()
    {
        var merges = GenreNameRules.FindMerges(
        [
            G(1, "Fantasy"), G(2, "Fantasies", parent: 1), G(3, "Fantasys", parent: 2),
        ]);

        Assert.Empty(merges);
    }

    [Fact]
    public void FindMerges_sourceMatchingSeveral_picksSameNameThenMostWorksThenLowestId()
    {
        var merges = GenreNameRules.FindMerges(
        [
            G(1, "Adventures", works: 9),
            G(2, "Adventure", works: 3),
            G(3, "Adventure", works: 3),
            G(4, "Adventurer", works: 0),
        ]);

        var source4 = Assert.Single(merges, m => m.Source.Id == 4);
        Assert.Equal(1, source4.Target.Id);
        Assert.Equal(GenreNameMatch.OneCharacterApart, source4.Match);
        Assert.Equal(1, Assert.Single(merges, m => m.Source.Id == 3).Target.Id);
        Assert.Equal(1, Assert.Single(merges, m => m.Source.Id == 2).Target.Id);
        Assert.DoesNotContain(merges, m => m.Source.Id == 1);
    }

    [Theory]
    [InlineData("  Space   Opera ", "Space Opera")]
    [InlineData("space opera", "Space Opera")]
    [InlineData("HISTORICAL FICTION", "Historical Fiction")]
    [InlineData("history of the world", "History of the World")]
    [InlineData("the lord of the rings", "The Lord of the Rings")]
    [InlineData("high (epic) fantasy", "High (Epic) Fantasy")]
    [InlineData("SF", "SF")]
    [InlineData("Science Fiction", "Science Fiction")]
    [InlineData("Sci-Fi and fantasy", "Sci-Fi and fantasy")]
    public void TidyName_fixesWhitespaceAndWholeNameCase_only(string name, string expected) =>
        Assert.Equal(expected, GenreNameRules.TidyName(name));
}
