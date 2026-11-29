using BookTracker.Data;
using BookTracker.Data.Models;
using Xunit;

namespace BookTracker.Tests;

// Pure domain unit tests for the Genre entity — no EF, no container. Covers the
// name rule (Create / Rename), the hierarchy (MoveUnder, IsDescendantOf) and
// MergeInto. Name uniqueness is a cross-row rule tested on the handlers.
[Trait("Category", TestCategories.Unit)]
public class GenreAggregateTests
{
    // --- Name ----------------------------------------------------------------

    [Fact]
    public void Create_trimsName_andIsTopLevel()
    {
        var genre = Genre.Create("  Space Opera  ");

        Assert.Equal("Space Opera", genre.Name);
        Assert.Null(genre.ParentGenre);
        Assert.Null(genre.ParentGenreId);
    }

    [Fact]
    public void Create_withParent_linksBothSides()
    {
        var sf = Genre.Create("Science Fiction");

        var opera = Genre.Create("Space Opera", sf);

        Assert.Same(sf, opera.ParentGenre);
        Assert.Same(opera, Assert.Single(sf.Children));
    }

    [Fact]
    public void Create_withSavedParent_setsTheKey()
    {
        var sf = Genre.Create("Science Fiction");
        sf.Id = 7;

        Assert.Equal(7, Genre.Create("Space Opera", sf).ParentGenreId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_blankName_throws(string name)
    {
        Assert.Throws<DomainRuleException>(() => Genre.Create(name));
    }

    [Fact]
    public void Rename_trims()
    {
        var genre = Genre.Create("Horor");

        genre.Rename("  Horror ");

        Assert.Equal("Horror", genre.Name);
    }

    [Fact]
    public void Rename_blank_throws_andKeepsTheName()
    {
        var genre = Genre.Create("Horror");

        Assert.Throws<DomainRuleException>(() => genre.Rename(" "));
        Assert.Equal("Horror", genre.Name);
    }

    [Fact]
    public void Rename_acceptsTheMaxLength_afterTrimming()
    {
        var genre = Genre.Create("Horror");
        var longest = new string('a', Genre.NameMaxLength);

        genre.Rename($"  {longest}  ");

        Assert.Equal(longest, genre.Name);
    }

    [Fact]
    public void Rename_overMaxLength_throws()
    {
        var genre = Genre.Create("Horror");

        Assert.Throws<DomainRuleException>(() => genre.Rename(new string('a', Genre.NameMaxLength + 1)));
        Assert.Equal("Horror", genre.Name);
    }

    // --- Hierarchy -----------------------------------------------------------

    [Fact]
    public void MoveUnder_reparents_andUpdatesBothParentsChildren()
    {
        var fiction = Genre.Create("Fiction");
        var fantasy = Genre.Create("Fantasy");
        var comic = Genre.Create("Comic Fantasy", fiction);

        comic.MoveUnder(fantasy);

        Assert.Same(fantasy, comic.ParentGenre);
        Assert.Empty(fiction.Children);
        Assert.Same(comic, Assert.Single(fantasy.Children));
    }

    [Fact]
    public void MoveUnder_null_makesItTopLevel()
    {
        var fiction = Genre.Create("Fiction");
        var fantasy = Genre.Create("Fantasy", fiction);

        fantasy.MoveUnder(null);

        Assert.Null(fantasy.ParentGenre);
        Assert.Null(fantasy.ParentGenreId);
        Assert.Empty(fiction.Children);
    }

    [Fact]
    public void MoveUnder_itself_throws()
    {
        var fantasy = Genre.Create("Fantasy");

        Assert.Throws<DomainRuleException>(() => fantasy.MoveUnder(fantasy));
        Assert.Null(fantasy.ParentGenre);
    }

    [Fact]
    public void MoveUnder_itsOwnDescendant_throws()
    {
        var fiction = Genre.Create("Fiction");
        var fantasy = Genre.Create("Fantasy", fiction);
        var comic = Genre.Create("Comic Fantasy", fantasy);

        Assert.Throws<DomainRuleException>(() => fiction.MoveUnder(comic));
        Assert.Null(fiction.ParentGenre);
        Assert.Same(fiction, fantasy.ParentGenre);
    }

    [Fact]
    public void IsDescendantOf_walksTheWholeChain()
    {
        var fiction = Genre.Create("Fiction");
        var fantasy = Genre.Create("Fantasy", fiction);
        var comic = Genre.Create("Comic Fantasy", fantasy);

        Assert.True(comic.IsDescendantOf(fiction));
        Assert.True(comic.IsDescendantOf(fantasy));
        Assert.False(fiction.IsDescendantOf(comic));
        Assert.False(comic.IsDescendantOf(comic));
    }

    // --- MergeInto -----------------------------------------------------------

    [Fact]
    public void MergeInto_swapsTheSourceForTheTarget_keepingOrderAndOtherGenres()
    {
        var scifi = Genre.Create("Sci-Fi");
        var sf = Genre.Create("Science Fiction");
        var horror = Genre.Create("Horror");
        var work = TestWorks.Work("Alien", genres: [horror, scifi]);

        scifi.MergeInto(sf, [work]);

        Assert.Equal([horror, sf], work.Genres);
    }

    [Fact]
    public void MergeInto_aWorkAlreadyOnTheTarget_linksItOnce()
    {
        var scifi = Genre.Create("Sci-Fi");
        var sf = Genre.Create("Science Fiction");
        var work = TestWorks.Work("Dune", genres: [sf, scifi]);

        scifi.MergeInto(sf, [work]);

        Assert.Same(sf, Assert.Single(work.Genres));
    }

    [Fact]
    public void MergeInto_movesTheChildrenUnderTheTarget()
    {
        var scifi = Genre.Create("Sci-Fi");
        var sf = Genre.Create("Science Fiction");
        var opera = Genre.Create("Space Opera", scifi);
        var cyber = Genre.Create("Cyberpunk", scifi);

        scifi.MergeInto(sf, []);

        Assert.Same(sf, opera.ParentGenre);
        Assert.Same(sf, cyber.ParentGenre);
        Assert.Empty(scifi.Children);
        Assert.Equal([opera, cyber], sf.Children);
    }

    [Fact]
    public void MergeInto_itsOwnParent_movesTheChildrenUp()
    {
        var sf = Genre.Create("Science Fiction");
        var opera = Genre.Create("Space Opera", sf);
        var military = Genre.Create("Military Space Opera", opera);

        opera.MergeInto(sf, []);

        Assert.Same(sf, military.ParentGenre);
    }

    [Fact]
    public void MergeInto_itself_throws()
    {
        var sf = Genre.Create("Science Fiction");
        var work = TestWorks.Work("Dune", genres: [sf]);

        Assert.Throws<DomainRuleException>(() => sf.MergeInto(sf, [work]));
        Assert.Same(sf, Assert.Single(work.Genres));
    }

    [Fact]
    public void MergeInto_aDescendant_throws_andChangesNothing()
    {
        var fiction = Genre.Create("Fiction");
        var fantasy = Genre.Create("Fantasy", fiction);
        var comic = Genre.Create("Comic Fantasy", fantasy);
        var work = TestWorks.Work("Discworld", genres: [fiction]);

        Assert.Throws<DomainRuleException>(() => fiction.MergeInto(comic, [work]));

        Assert.Same(fiction, Assert.Single(work.Genres));
        Assert.Same(fiction, fantasy.ParentGenre);
    }
}
