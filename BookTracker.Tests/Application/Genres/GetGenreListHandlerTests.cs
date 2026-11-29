using BookTracker.Application.Genres;
using BookTracker.Data.Models;

namespace BookTracker.Tests;

// Integration tests for the /genres read-model: every genre by name, with its
// parent's id, the works carrying it and the sub-genres directly under it.
[Trait("Category", TestCategories.Integration)]
public class GetGenreListHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    [Fact]
    public async Task ReturnsGenresByName_WithParentIdWorkCountAndChildCount()
    {
        int fictionId;
        using (var db = _factory.CreateDbContext())
        {
            var fiction = Genre.Create("Fiction");
            var fantasy = Genre.Create("Fantasy", fiction);
            var crime = Genre.Create("Crime", fiction);
            var unused = Genre.Create("Unused");
            var author = Author.Create("A");

            db.Genres.AddRange(fiction, fantasy, crime, unused);
            db.Books.AddRange(
                TestBooks.Book("One", works: [TestWorks.Work("One", author, genres: [fantasy])]),
                TestBooks.Book("Two", works: [TestWorks.Work("Two", author, genres: [fantasy, fiction])]),
                TestBooks.Book("Three", works: [TestWorks.Work("Three", author, genres: [crime])]));
            await db.SaveChangesAsync();
            fictionId = fiction.Id;
        }

        var items = await new GetGenreListHandler(_factory).HandleAsync(new GetGenreList());

        Assert.Equal(["Crime", "Fantasy", "Fiction", "Unused"], items.Select(g => g.Name));

        var fantasyItem = items.Single(g => g.Name == "Fantasy");
        Assert.Equal(fictionId, fantasyItem.ParentGenreId);
        Assert.Equal(2, fantasyItem.WorkCount);
        Assert.Equal(0, fantasyItem.ChildCount);

        var fictionItem = items.Single(g => g.Name == "Fiction");
        Assert.Null(fictionItem.ParentGenreId);
        Assert.Equal(1, fictionItem.WorkCount);
        Assert.Equal(2, fictionItem.ChildCount);

        var unusedItem = items.Single(g => g.Name == "Unused");
        Assert.Equal(0, unusedItem.WorkCount);
        Assert.Equal(0, unusedItem.ChildCount);
    }

    [Fact]
    public async Task NoGenres_ReturnsEmpty()
    {
        var items = await new GetGenreListHandler(_factory).HandleAsync(new GetGenreList());

        Assert.Empty(items);
    }
}
