using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests.Application.Tidy.Genres;

// Integration tests for the GenreMerge and GenreRename appliers against the
// real database: the change made through the existing commands, and the refusals.
[Trait("Category", TestCategories.Integration)]
public class GenreAppliersTests
{
    private readonly TestDbContextFactory _factory = new();
    private readonly GenreMergeApplier _merge;
    private readonly GenreRenameApplier _rename;

    public GenreAppliersTests()
    {
        var dispatcher = TestDispatcher.For(_factory);
        _merge = new GenreMergeApplier(dispatcher);
        _rename = new GenreRenameApplier(dispatcher);
    }

    private async Task<Dictionary<string, int>> SeedAsync(params string[] names)
    {
        await using var db = _factory.CreateDbContext();
        var genres = names.Select(n => Genre.Create(n)).ToList();
        db.Genres.AddRange(genres);
        await db.SaveChangesAsync();
        return genres.ToDictionary(g => g.Name, g => g.Id);
    }

    private Task MergeAsync(int sourceId, string sourceName, int targetId, string targetName, string? subject = null) =>
        _merge.ApplyAsync(
            new TidyProposalToApply(1, TidyProposalKind.GenreMerge, subject ?? $"genre:{sourceId}",
                new GenreMergePayload(sourceId, sourceName, targetId, targetName).Serialize()),
            CancellationToken.None);

    private Task RenameAsync(int id, string current, string proposed) =>
        _rename.ApplyAsync(
            new TidyProposalToApply(1, TidyProposalKind.GenreRename, $"genre:{id}",
                new GenreRenamePayload(id, current, proposed).Serialize()),
            CancellationToken.None);

    private async Task<List<string>> NamesAsync()
    {
        await using var db = _factory.CreateDbContext();
        return await db.Genres.AsNoTracking().Select(g => g.Name).OrderBy(n => n).ToListAsync();
    }

    [Fact]
    public void Kinds()
    {
        Assert.Equal(TidyProposalKind.GenreMerge, _merge.Kind);
        Assert.Equal(TidyProposalKind.GenreRename, _rename.Kind);
    }

    [Fact]
    public async Task Merge_movesTheWorks_andDeletesTheSource()
    {
        var ids = await SeedAsync("Short Story", "Short Stories");
        await using (var db = _factory.CreateDbContext())
        {
            var source = await db.Genres.SingleAsync(g => g.Id == ids["Short Stories"]);
            db.Books.Add(TestBooks.Book("Tales", works: [TestWorks.Work("Tale", Author.Create("Anne Author"), genres: [source])]));
            await db.SaveChangesAsync();
        }

        await MergeAsync(ids["Short Stories"], "Short Stories", ids["Short Story"], "Short Story");

        Assert.Equal(["Short Story"], await NamesAsync());
        await using var check = _factory.CreateDbContext();
        var work = await check.Works.AsNoTracking().Include(w => w.Genres).SingleAsync();
        Assert.Equal([ids["Short Story"]], work.Genres.Select(g => g.Id));
    }

    [Fact]
    public async Task Merge_aGenreRenamedSinceTheProposal_isRefused_andNothingChanges()
    {
        var ids = await SeedAsync("Short Story", "Short Tales");

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            MergeAsync(ids["Short Tales"], "Short Stories", ids["Short Story"], "Short Story"));

        Assert.Contains("changed", ex.Message);
        Assert.Equal(["Short Story", "Short Tales"], await NamesAsync());
    }

    [Fact]
    public async Task Merge_aGoneTarget_isRefused()
    {
        var ids = await SeedAsync("Short Stories");

        await Assert.ThrowsAsync<DomainRuleException>(() =>
            MergeAsync(ids["Short Stories"], "Short Stories", ids["Short Stories"] + 100, "Short Story"));

        Assert.Equal(["Short Stories"], await NamesAsync());
    }

    [Fact]
    public async Task Merge_intoADescendant_becomesADomainRuleWithTheCommandsMessage()
    {
        await using var db = _factory.CreateDbContext();
        var parent = Genre.Create("Fantasy");
        var child = Genre.Create("Fantasies", parent);
        db.Genres.AddRange(parent, child);
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            MergeAsync(parent.Id, "Fantasy", child.Id, "Fantasies"));

        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        Assert.Equal(["Fantasies", "Fantasy"], await NamesAsync());
    }

    [Theory]
    [InlineData("not json", "genre:1")]
    [InlineData("{}", "genre:1")]
    [InlineData("""{"sourceId":2,"sourceName":"A","targetId":3,"targetName":"B"}""", "genre:1")]
    [InlineData("""{"sourceId":1,"sourceName":"A","targetId":3,"targetName":"B"}""", "book:1")]
    public async Task Merge_unreadableProposal_throwsADomainRule(string payload, string subject)
    {
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            _merge.ApplyAsync(new TidyProposalToApply(1, TidyProposalKind.GenreMerge, subject, payload), CancellationToken.None));
    }

    [Fact]
    public async Task Rename_renamesTheGenre()
    {
        var ids = await SeedAsync("historical   fiction");

        await RenameAsync(ids["historical   fiction"], "historical   fiction", "Historical Fiction");

        Assert.Equal(["Historical Fiction"], await NamesAsync());
    }

    [Fact]
    public async Task Rename_twice_isDoneTheSecondTime()
    {
        var ids = await SeedAsync("horror");

        await RenameAsync(ids["horror"], "horror", "Horror");
        await RenameAsync(ids["horror"], "horror", "Horror");

        Assert.Equal(["Horror"], await NamesAsync());
    }

    [Fact]
    public async Task Rename_aGenreChangedSinceTheProposal_isRefused()
    {
        var ids = await SeedAsync("Horrors");

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => RenameAsync(ids["Horrors"], "horror", "Horror"));

        Assert.Contains("changed", ex.Message);
        Assert.Equal(["Horrors"], await NamesAsync());
    }

    [Fact]
    public async Task Rename_aGoneGenre_isRefused()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() => RenameAsync(999, "horror", "Horror"));
    }

    [Fact]
    public async Task Rename_toANameAnotherGenreHasNow_becomesADomainRule()
    {
        var ids = await SeedAsync("horror", "Horror Stories");

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => RenameAsync(ids["horror"], "horror", "Horror Stories"));

        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        Assert.Equal(["horror", "Horror Stories"], await NamesAsync());
    }

    [Theory]
    [InlineData("not json", "genre:1")]
    [InlineData("""{"genreId":2,"currentName":"a","proposedName":"A"}""", "genre:1")]
    [InlineData("""{"genreId":1,"currentName":"a","proposedName":"A"}""", "book:1")]
    public async Task Rename_unreadableProposal_throwsADomainRule(string payload, string subject)
    {
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            _rename.ApplyAsync(new TidyProposalToApply(1, TidyProposalKind.GenreRename, subject, payload), CancellationToken.None));
    }
}
