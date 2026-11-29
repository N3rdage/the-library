using BookTracker.Application;
using BookTracker.Application.Genres;
using BookTracker.Data;
using BookTracker.Web.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.ViewModels;

// Thin unit tests for the VM-side of /genres: the tree arrangement, the merge
// targets and the toast + reload wiring around the write commands. The data
// reads and write effects are covered by GetGenreListHandlerTests /
// GenreAdminCommandsTests.
[Trait("Category", TestCategories.Unit)]
public class GenreListViewModelTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private async Task<GenreListViewModel> LoadedVm(params GenreListItem[] items)
    {
        _dispatcher.Query(Arg.Any<GetGenreList>(), Arg.Any<CancellationToken>()).Returns(items);
        var vm = new GenreListViewModel(_dispatcher);
        await vm.LoadAsync();
        return vm;
    }

    // Fiction (1) > Fantasy (2) > Epic (4); Fiction > Crime (3); Zoology (5).
    private Task<GenreListViewModel> LoadedTree() => LoadedVm(
        new GenreListItem(3, "Crime", 1, 1, 0),
        new GenreListItem(4, "Epic", 2, 0, 0),
        new GenreListItem(2, "Fantasy", 1, 2, 1),
        new GenreListItem(1, "Fiction", null, 0, 2),
        new GenreListItem(5, "Zoology", null, 0, 0));

    [Fact]
    public async Task LoadAsync_ArrangesTopLevelByName_WithSubGenresNestedBeneath()
    {
        var vm = await LoadedTree();

        Assert.False(vm.Loading);
        Assert.Equal(
            [("Fiction", 0), ("Crime", 1), ("Fantasy", 1), ("Epic", 2), ("Zoology", 0)],
            vm.Tree.Select(r => (r.Genre.Name, r.Depth)));
    }

    [Fact]
    public async Task MergeTargets_ExcludeTheGenreAndItsDescendants()
    {
        var vm = await LoadedTree();

        var targets = vm.MergeTargets(2, null).Select(g => g.Name);

        Assert.Equal(["Crime", "Fiction", "Zoology"], targets);
    }

    [Fact]
    public async Task MergeTargets_NarrowByTerm_IgnoringCase()
    {
        var vm = await LoadedTree();

        var targets = vm.MergeTargets(5, "FI").Select(g => g.Name);

        Assert.Equal(["Fiction"], targets);
    }

    [Fact]
    public async Task AddAsync_OnSuccess_SetsMessage_AndReloads()
    {
        var vm = await LoadedVm();
        _dispatcher.Send(Arg.Any<AddGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Ok("Added \"Horror\"."));

        await vm.AddAsync("Horror", null);

        Assert.Equal("Added \"Horror\".", vm.SuccessMessage);
        Assert.Null(vm.Error);
        await _dispatcher.Received(1).Send(
            Arg.Is<AddGenre>(c => c.Name == "Horror" && c.ParentGenreId == null), Arg.Any<CancellationToken>());
        await _dispatcher.Received(2).Query(Arg.Any<GetGenreList>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RenameAsync_OnRefusal_SetsError_DoesNotReload()
    {
        var vm = await LoadedVm(new GenreListItem(1, "Fantasy", null, 0, 0));
        _dispatcher.Send(Arg.Any<RenameGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Error("A genre named \"Crime\" already exists."));

        await vm.RenameAsync(1, "Crime");

        Assert.Contains("already exists", vm.Error);
        Assert.Null(vm.SuccessMessage);
        await _dispatcher.Received(1).Query(Arg.Any<GetGenreList>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MergeAsync_OnSuccess_DispatchesSourceAndTarget_AndReloads()
    {
        var vm = await LoadedTree();
        _dispatcher.Send(Arg.Any<MergeGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Ok("Merged \"Zoology\" into \"Fiction\" (0 works moved)."));

        await vm.MergeAsync(5, 1);

        Assert.Equal("Merged \"Zoology\" into \"Fiction\" (0 works moved).", vm.SuccessMessage);
        await _dispatcher.Received(1).Send(
            Arg.Is<MergeGenre>(c => c.SourceGenreId == 5 && c.TargetGenreId == 1), Arg.Any<CancellationToken>());
        await _dispatcher.Received(2).Query(Arg.Any<GetGenreList>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAsync_DomainRefusal_SetsError_DoesNotReload()
    {
        var vm = await LoadedVm(new GenreListItem(1, "Fantasy", null, 0, 0));
        _dispatcher.Send(Arg.Any<DeleteGenre>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Genre 1 not found."));

        await vm.DeleteAsync(1);

        Assert.Equal("Genre 1 not found.", vm.Error);
        await _dispatcher.Received(1).Query(Arg.Any<GetGenreList>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RenameAsync_RefusalAfterSuccess_ClearsTheEarlierSuccessMessage()
    {
        var vm = await LoadedVm(new GenreListItem(1, "Fantasy", null, 0, 0));
        _dispatcher.Send(Arg.Any<RenameGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Ok("Renamed to \"Epic\"."), GenreAdminResult.Error("Nope."));

        await vm.RenameAsync(1, "Epic");
        await vm.RenameAsync(1, "Crime");

        Assert.Null(vm.SuccessMessage);
        Assert.Equal("Nope.", vm.Error);
    }
}
