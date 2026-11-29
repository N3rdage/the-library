using BookTracker.Application.Genres;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests;

// Integration tests for the genre admin commands against the real database:
// AddGenre, RenameGenre, MergeGenre (the data movement and the book bump) and
// DeleteGenre, with each one's refusals.
[Trait("Category", TestCategories.Integration)]
public class GenreAdminCommandsTests
{
    private readonly TestDbContextFactory _factory = new();

    // Let the seed's UpdatedAt fall on an earlier tick than the change's.
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(20);

    private Task<GenreAdminResult> Add(string name, int? parentId = null) =>
        new AddGenreHandler(_factory).HandleAsync(new AddGenre(name, parentId));

    private Task<GenreAdminResult> Rename(int id, string name) =>
        new RenameGenreHandler(_factory).HandleAsync(new RenameGenre(id, name));

    private Task<GenreAdminResult> Merge(int sourceId, int targetId) =>
        new MergeGenreHandler(_factory).HandleAsync(new MergeGenre(sourceId, targetId));

    private Task<GenreAdminResult> Delete(int id) =>
        new DeleteGenreHandler(_factory).HandleAsync(new DeleteGenre(id));

    private async Task<Dictionary<string, int>> SeedGenresAsync(params Genre[] genres)
    {
        using var db = _factory.CreateDbContext();
        db.Genres.AddRange(genres);
        await db.SaveChangesAsync();
        return genres.ToDictionary(g => g.Name, g => g.Id);
    }

    private async Task<Genre?> LoadAsync(string name)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Genres.AsNoTracking().SingleOrDefaultAsync(g => g.Name == name);
    }

    private async Task<Dictionary<int, DateTime>> UpdatedAtByBookAsync()
    {
        await using var db = _factory.CreateDbContext();
        return await db.Books.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.UpdatedAt);
    }

    // --- AddGenre ------------------------------------------------------------

    [Fact]
    public async Task Add_topLevel_trimsAndSaves()
    {
        var result = await Add("  Space Opera  ");

        Assert.True(result.Success);
        Assert.Equal("Added \"Space Opera\".", result.SuccessMessage);
        var saved = await LoadAsync("Space Opera");
        Assert.NotNull(saved);
        Assert.Null(saved.ParentGenreId);
    }

    [Fact]
    public async Task Add_underAParent_linksIt()
    {
        var ids = await SeedGenresAsync(Genre.Create("Science Fiction"));

        var result = await Add("Space Opera", ids["Science Fiction"]);

        Assert.True(result.Success);
        Assert.Equal("Added \"Space Opera\" under \"Science Fiction\".", result.SuccessMessage);
        Assert.Equal(ids["Science Fiction"], (await LoadAsync("Space Opera"))!.ParentGenreId);
    }

    [Fact]
    public async Task Add_aTakenName_inAnotherCase_isRefused()
    {
        await SeedGenresAsync(Genre.Create("Horror"));

        var result = await Add("  HORROR ");

        Assert.False(result.Success);
        Assert.Equal("A genre named \"HORROR\" already exists.", result.ErrorMessage);
        using var db = _factory.CreateDbContext();
        Assert.Equal(1, await db.Genres.CountAsync());
    }

    [Fact]
    public async Task Add_aBlankName_isRefused()
    {
        var result = await Add("   ");

        Assert.False(result.Success);
        Assert.Equal("Genre name is required.", result.ErrorMessage);
        using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.Genres.CountAsync());
    }

    [Fact]
    public async Task Add_anOverLongName_isRefused()
    {
        var result = await Add(new string('a', Genre.NameMaxLength + 1));

        Assert.False(result.Success);
        using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.Genres.CountAsync());
    }

    [Fact]
    public async Task Add_underAMissingParent_isRefused()
    {
        var result = await Add("Space Opera", parentId: 999_999);

        Assert.False(result.Success);
        Assert.Equal("The parent genre no longer exists.", result.ErrorMessage);
        Assert.Null(await LoadAsync("Space Opera"));
    }

    // --- RenameGenre ---------------------------------------------------------

    [Fact]
    public async Task Rename_trimsAndSaves()
    {
        var ids = await SeedGenresAsync(Genre.Create("Horor"));

        var result = await Rename(ids["Horor"], "  Horror ");

        Assert.True(result.Success);
        Assert.Equal("Renamed to \"Horror\".", result.SuccessMessage);
        Assert.Equal(ids["Horor"], (await LoadAsync("Horror"))!.Id);
    }

    [Fact]
    public async Task Rename_toAnotherGenresName_inAnotherCase_isRefused()
    {
        var ids = await SeedGenresAsync(Genre.Create("Horror"), Genre.Create("Horor"));

        var result = await Rename(ids["Horor"], "horror");

        Assert.False(result.Success);
        Assert.Equal("A genre named \"horror\" already exists.", result.ErrorMessage);
        Assert.NotNull(await LoadAsync("Horor"));
    }

    [Fact]
    public async Task Rename_changingOnlyTheCaseOfItsOwnName_isAllowed()
    {
        var ids = await SeedGenresAsync(Genre.Create("science fiction"));

        var result = await Rename(ids["science fiction"], "Science Fiction");

        Assert.True(result.Success);
        await using var db = _factory.CreateDbContext();
        Assert.Equal("Science Fiction", (await db.Genres.SingleAsync()).Name);
    }

    [Fact]
    public async Task Rename_blank_isRefused()
    {
        var ids = await SeedGenresAsync(Genre.Create("Horror"));

        var result = await Rename(ids["Horror"], " ");

        Assert.False(result.Success);
        Assert.Equal("Genre name is required.", result.ErrorMessage);
        Assert.NotNull(await LoadAsync("Horror"));
    }

    [Fact]
    public async Task Rename_aMissingGenre_isRefused()
    {
        var result = await Rename(999_999, "Horror");

        Assert.False(result.Success);
        Assert.Equal("That genre no longer exists.", result.ErrorMessage);
    }

    [Fact]
    public async Task Rename_leavesTheBooksUpdatedAtAlone()
    {
        int genreId;
        using (var db = _factory.CreateDbContext())
        {
            var horror = Genre.Create("Horor");
            db.Books.Add(TestBooks.Book("It", works: [TestWorks.Work("It", Author.Create("Stephen King"), genres: [horror])]));
            await db.SaveChangesAsync();
            genreId = horror.Id;
        }
        var before = await UpdatedAtByBookAsync();
        await Task.Delay(Tick);

        await Rename(genreId, "Horror");

        Assert.Equal(before, await UpdatedAtByBookAsync());
    }

    // --- MergeGenre ----------------------------------------------------------

    private sealed record MergeSeed(
        int SourceId, int TargetId, int HorrorId, int OperaId,
        int SourceOnlyWorkId, int BothWorkId, int UntouchedWorkId,
        int SourceBookId, int BothBookId, int UntouchedBookId);

    // Sci-Fi (the source, parent of Space Opera) merges into Science Fiction.
    // "Alien" carries Horror and Sci-Fi; "Dune" carries Science Fiction and
    // Sci-Fi; "Carrie" carries only Horror. Each work is in its own book.
    private async Task<MergeSeed> SeedMergeAsync()
    {
        using var db = _factory.CreateDbContext();
        var scifi = Genre.Create("Sci-Fi");
        var sf = Genre.Create("Science Fiction");
        var horror = Genre.Create("Horror");
        var opera = Genre.Create("Space Opera", scifi);
        var author = Author.Create("Anne Author");
        var alien = TestWorks.Work("Alien", author, genres: [horror, scifi]);
        var dune = TestWorks.Work("Dune", author, genres: [sf, scifi]);
        var carrie = TestWorks.Work("Carrie", author, genres: [horror]);
        var alienBook = TestBooks.Book("Alien", works: [alien]);
        var duneBook = TestBooks.Book("Dune", works: [dune]);
        var carrieBook = TestBooks.Book("Carrie", works: [carrie]);
        db.Genres.Add(opera);
        db.Books.AddRange(alienBook, duneBook, carrieBook);
        await db.SaveChangesAsync();
        return new MergeSeed(
            scifi.Id, sf.Id, horror.Id, opera.Id,
            alien.Id, dune.Id, carrie.Id,
            alienBook.Id, duneBook.Id, carrieBook.Id);
    }

    private async Task<Dictionary<int, int[]>> GenresByWorkAsync()
    {
        await using var db = _factory.CreateDbContext();
        var works = await db.Works.AsNoTracking().Include(w => w.Genres).ToListAsync();
        return works.ToDictionary(w => w.Id, w => w.Genres.Select(g => g.Id).Order().ToArray());
    }

    [Fact]
    public async Task Merge_movesEveryWorkToTheTarget_withoutDuplicateLinks()
    {
        var s = await SeedMergeAsync();

        var result = await Merge(s.SourceId, s.TargetId);

        Assert.True(result.Success);
        Assert.Equal(
            "Merged \"Sci-Fi\" into \"Science Fiction\" (2 works and 1 sub-genre moved).",
            result.SuccessMessage);
        var genres = await GenresByWorkAsync();
        Assert.Equal(new[] { s.HorrorId, s.TargetId }.Order(), genres[s.SourceOnlyWorkId]);
        Assert.Equal([s.TargetId], genres[s.BothWorkId]);
        Assert.Equal([s.HorrorId], genres[s.UntouchedWorkId]);
    }

    [Fact]
    public async Task Merge_reparentsTheChildren_andDeletesTheSource()
    {
        var s = await SeedMergeAsync();

        await Merge(s.SourceId, s.TargetId);

        await using var db = _factory.CreateDbContext();
        Assert.False(await db.Genres.AnyAsync(g => g.Id == s.SourceId));
        Assert.Equal(s.TargetId, (await db.Genres.SingleAsync(g => g.Id == s.OperaId)).ParentGenreId);
    }

    [Fact]
    public async Task Merge_bumpsTheBooksOfMovedWorks_only()
    {
        var s = await SeedMergeAsync();
        var before = await UpdatedAtByBookAsync();
        await Task.Delay(Tick);

        await Merge(s.SourceId, s.TargetId);

        var after = await UpdatedAtByBookAsync();
        Assert.True(after[s.SourceBookId] > before[s.SourceBookId]);
        Assert.True(after[s.BothBookId] > before[s.BothBookId]);
        Assert.Equal(before[s.UntouchedBookId], after[s.UntouchedBookId]);
    }

    [Fact]
    public async Task Merge_intoItsOwnParent_movesTheChildrenUp()
    {
        var sf = Genre.Create("Science Fiction");
        var opera = Genre.Create("Space Opera", sf);
        var military = Genre.Create("Military Space Opera", opera);
        var ids = await SeedGenresAsync(sf, opera, military);

        var result = await Merge(ids["Space Opera"], ids["Science Fiction"]);

        Assert.True(result.Success);
        Assert.Equal(ids["Science Fiction"], (await LoadAsync("Military Space Opera"))!.ParentGenreId);
        Assert.Null(await LoadAsync("Space Opera"));
    }

    [Fact]
    public async Task Merge_intoItself_isRefused()
    {
        var ids = await SeedGenresAsync(Genre.Create("Horror"));

        var result = await Merge(ids["Horror"], ids["Horror"]);

        Assert.False(result.Success);
        Assert.Equal("A genre can't be merged into itself.", result.ErrorMessage);
        Assert.NotNull(await LoadAsync("Horror"));
    }

    [Fact]
    public async Task Merge_intoADescendant_isRefused_andChangesNothing()
    {
        var s = await SeedMergeAsync();

        var result = await Merge(s.SourceId, s.OperaId);

        Assert.False(result.Success);
        Assert.Equal("\"Sci-Fi\" can't be merged into \"Space Opera\", which sits under it.", result.ErrorMessage);
        var genres = await GenresByWorkAsync();
        Assert.Equal(new[] { s.HorrorId, s.SourceId }.Order(), genres[s.SourceOnlyWorkId]);
        Assert.Equal(new[] { s.TargetId, s.SourceId }.Order(), genres[s.BothWorkId]);
        Assert.Equal(s.SourceId, (await LoadAsync("Space Opera"))!.ParentGenreId);
    }

    [Fact]
    public async Task Merge_aMissingGenre_isRefused()
    {
        var ids = await SeedGenresAsync(Genre.Create("Horror"));

        var result = await Merge(ids["Horror"], 999_999);

        Assert.False(result.Success);
        Assert.Equal("That genre no longer exists.", result.ErrorMessage);
        Assert.NotNull(await LoadAsync("Horror"));
    }

    // --- DeleteGenre ---------------------------------------------------------

    [Fact]
    public async Task Delete_anUnusedGenre_deletesIt()
    {
        var ids = await SeedGenresAsync(Genre.Create("Typo"));

        var result = await Delete(ids["Typo"]);

        Assert.True(result.Success);
        Assert.Equal("Deleted \"Typo\".", result.SuccessMessage);
        Assert.Null(await LoadAsync("Typo"));
    }

    [Fact]
    public async Task Delete_whileOnAWork_isRefused()
    {
        int genreId;
        using (var db = _factory.CreateDbContext())
        {
            var horror = Genre.Create("Horror");
            db.Books.Add(TestBooks.Book("It", works: [TestWorks.Work("It", Author.Create("Stephen King"), genres: [horror])]));
            await db.SaveChangesAsync();
            genreId = horror.Id;
        }

        var result = await Delete(genreId);

        Assert.False(result.Success);
        Assert.Equal(
            "\"Horror\" is on 1 work, so it can't be deleted. Merge it into another genre instead.",
            result.ErrorMessage);
        Assert.NotNull(await LoadAsync("Horror"));
    }

    [Fact]
    public async Task Delete_whileItHasSubGenres_isRefused()
    {
        var sf = Genre.Create("Science Fiction");
        var ids = await SeedGenresAsync(sf, Genre.Create("Space Opera", sf), Genre.Create("Cyberpunk", sf));

        var result = await Delete(ids["Science Fiction"]);

        Assert.False(result.Success);
        Assert.Equal(
            "\"Science Fiction\" has 2 sub-genres, so it can't be deleted. Merge it into another genre instead.",
            result.ErrorMessage);
        Assert.NotNull(await LoadAsync("Science Fiction"));
    }

    [Fact]
    public async Task Delete_aMissingGenre_isRefused()
    {
        var result = await Delete(999_999);

        Assert.False(result.Success);
        Assert.Equal("That genre no longer exists.", result.ErrorMessage);
    }
}
