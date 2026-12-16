using BookTracker.Application.Books;
using BookTracker.Data.Models;
using Xunit;

namespace BookTracker.Tests;

// Integration tests for the "Various authors" rule: a book whose works do not
// share a lead author is grouped, filtered and listed as various, and stays
// findable under each contributor.
[Trait("Category", TestCategories.Integration)]
public class LibraryVariousAuthorsTests
{
    private readonly TestDbContextFactory _factory = new();

    private static LibraryFilter Filter(string? search = null, string? author = null, bool various = false) =>
        new(search, null, 0, 0, 0, author, null, VariousAuthors: various);

    private async Task SeedAsync()
    {
        await using var db = _factory.CreateDbContext();
        var stoker = Author.Create("Bram Stoker");
        var poe = Author.Create("Edgar Allan Poe");
        var king = Author.Create("Stephen King");
        var bachman = TestAuthors.Alias("Richard Bachman", king);
        var preston = Author.Create("Douglas Preston");
        var child = Author.Create("Lincoln Child");

        // An anthology: the first work is Stoker's, the other is by someone else.
        db.Books.Add(TestBooks.Book("Vampires Anthology", works:
        [
            TestWorks.Work("Dracula's Guest", stoker),
            TestWorks.Work("The Tell-Tale Heart", poe),
        ]));
        // An omnibus of one author's works, one of them under a pen name.
        db.Books.Add(TestBooks.Book("Vampires King Omnibus", works:
        [
            TestWorks.Work("Salem's Lot", king),
            TestWorks.Work("The Regulators", bachman),
        ]));
        // A single work with co-authors.
        db.Books.Add(TestBooks.Book("Vampires Relic", works:
        [
            TestWorks.Work("Relic", authorships:
            [
                TestWorks.Authorship(preston, 0),
                TestWorks.Authorship(child, 1),
            ]),
        ]));
        // An omnibus of one author's works, each with a different translator at
        // the same Order as the author: translators do not make it various.
        var tolstoy = Author.Create("Leo Tolstoy");
        db.Books.Add(TestBooks.Book("Vampires Tolstoy Omnibus", works:
        [
            TestWorks.Work("The Family of the Vourdalak", authorships:
            [
                TestWorks.Authorship(Author.Create("Translator One"), 0, AuthorRole.Translator),
                TestWorks.Authorship(tolstoy, 0),
            ]),
            TestWorks.Work("Upyr", authorships:
            [
                TestWorks.Authorship(Author.Create("Translator Two"), 0, AuthorRole.Translator),
                TestWorks.Authorship(tolstoy, 0),
            ]),
        ]));
        await db.SaveChangesAsync();
    }

    private async Task<IReadOnlyList<GroupRow>> GroupsAsync(LibraryFilter filter) =>
        await new GetLibraryGroupsHandler(_factory).HandleAsync(new GetLibraryGroups(filter, LibraryGroupBy.Author));

    private async Task<List<string>> TitlesAsync(LibraryFilter filter)
    {
        var result = await new GetLibraryBooksHandler(_factory).HandleAsync(new GetLibraryBooks(filter, 1));
        return result.Books.Select(b => b.Title).OrderBy(t => t).ToList();
    }

    [Fact]
    public async Task SearchGrouping_putsTheAnthologyInVariousAuthorsLast()
    {
        await SeedAsync();

        var groups = await GroupsAsync(Filter(search: "Vampires"));

        Assert.Equal(["Douglas Preston", "Leo Tolstoy", "Stephen King", GroupRow.VariousLabel], groups.Select(g => g.Label));
        Assert.All(groups, g => Assert.Equal(1, g.Count));
        Assert.Equal(GroupRow.VariousKey, groups[^1].Key);
    }

    [Fact]
    public async Task SearchGrouping_filesABookWithNoAuthorRoleCreditUnderItsLeadCredit()
    {
        await using (var db = _factory.CreateDbContext())
        {
            var editor = Author.Create("Ellen Editor");
            db.Books.Add(TestBooks.Book("Vampires Edited", works:
            [
                TestWorks.Work("Vampires Edited", authorships:
                [
                    TestWorks.Authorship(editor, 0, AuthorRole.Editor),
                    TestWorks.Authorship(Author.Create("Colin Compiler"), 1, AuthorRole.Compiler),
                ]),
            ]));
            await db.SaveChangesAsync();
        }

        var groups = await GroupsAsync(Filter(search: "Vampires Edited"));

        Assert.Equal([("Ellen Editor", 1)], groups.Select(g => (g.Label, g.Count)));
    }

    [Fact]
    public async Task VariousFilter_listsExactlyTheGroupsBooks_andKeepsTheSearch()
    {
        await SeedAsync();

        Assert.Equal(["Vampires Anthology"], await TitlesAsync(Filter(search: "Vampires", various: true)));
        Assert.Empty(await TitlesAsync(Filter(search: "Relic", various: true)));
        Assert.Empty(await TitlesAsync(Filter(search: "Tolstoy", various: true)));
    }

    [Fact]
    public async Task EachContributor_stillFindsTheAnthology()
    {
        await SeedAsync();

        Assert.Equal(["Vampires Anthology"], await TitlesAsync(Filter(author: "Bram Stoker")));
        Assert.Equal(["Vampires Anthology"], await TitlesAsync(Filter(author: "Edgar Allan Poe")));

        var groups = await GroupsAsync(Filter(search: "Vampires", author: "Edgar Allan Poe"));
        Assert.Equal([("Edgar Allan Poe", 1)], groups.Select(g => (g.Label, g.Count)));
    }

    [Fact]
    public async Task DefaultGrouping_stillFansOutUnderEveryCreditedAuthor()
    {
        await SeedAsync();

        var groups = await GroupsAsync(Filter());

        Assert.Contains(groups, g => g.Label == "Bram Stoker" && g.Count == 1);
        Assert.Contains(groups, g => g.Label == "Edgar Allan Poe" && g.Count == 1);
        Assert.DoesNotContain(groups, g => g.Key == GroupRow.VariousKey);
    }

    [Fact]
    public async Task ListRow_namesAnAnthologyVariousAuthorsWithTheContributorCount()
    {
        await SeedAsync();

        var result = await new GetLibraryBooksHandler(_factory).HandleAsync(new GetLibraryBooks(Filter(search: "Vampires"), 1));
        var byTitle = result.Books.ToDictionary(b => b.Title);

        Assert.Equal("Various authors (2)", byTitle["Vampires Anthology"].Author);
        Assert.Equal("Stephen King, Richard Bachman", byTitle["Vampires King Omnibus"].Author);
        Assert.Equal("Douglas Preston, Lincoln Child", byTitle["Vampires Relic"].Author);
    }
}
