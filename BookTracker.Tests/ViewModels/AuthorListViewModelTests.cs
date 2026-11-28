using BookTracker.Application;
using BookTracker.Application.Authors;
using BookTracker.Web.ViewModels;
using NSubstitute;

namespace BookTracker.Tests.ViewModels;

// Thin unit tests for the VM-side of /authors: the in-memory free-text /
// show-aliases filtering over the GetAuthorList rows. The rollup counts and
// canonical/alias shape are covered by GetAuthorListHandlerTests.
[Trait("Category", TestCategories.Unit)]
public class AuthorListViewModelTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private static AuthorRow Canonical(int id, string name, params string[] aliases) =>
        new(id, name, null, null, aliases, 0, 0, 0, false);

    private static AuthorRow Alias(int id, string name, int canonicalId, string canonicalName) =>
        new(id, name, canonicalId, canonicalName, [], 0, 0, 0, false);

    private static AuthorRow Unused(int id, string name) =>
        new(id, name, null, null, [], 0, 0, 0, true);

    private void DeleteSucceeds() =>
        _dispatcher.Send(Arg.Any<DeleteAuthor>(), Arg.Any<CancellationToken>())
            .Returns(AuthorAdminResult.Ok("Deleted."));

    private async Task<AuthorListViewModel> LoadedVm(params AuthorRow[] rows)
    {
        _dispatcher.Query(Arg.Any<GetAuthorList>(), Arg.Any<CancellationToken>())
            .Returns(rows);
        var vm = new AuthorListViewModel(_dispatcher);
        await vm.LoadAsync();
        return vm;
    }

    [Fact]
    public async Task LoadAsync_PopulatesAuthors()
    {
        var vm = await LoadedVm(Canonical(1, "Stephen King", "Richard Bachman"));

        Assert.False(vm.Loading);
        Assert.Single(vm.Authors);
    }

    [Fact]
    public async Task FilteredAuthors_HidesAliases_WhenShowAliasesIsFalse()
    {
        var vm = await LoadedVm(
            Canonical(1, "Stephen King", "Richard Bachman"),
            Alias(2, "Richard Bachman", 1, "Stephen King"));

        Assert.Equal(2, vm.FilteredAuthors.Count());

        vm.ShowAliases = false;
        var only = Assert.Single(vm.FilteredAuthors);
        Assert.Equal("Stephen King", only.Name);
    }

    [Fact]
    public async Task FilteredAuthors_SearchIsAliasAware_AndCaseInsensitive()
    {
        // Typing "bachman" should surface King's row even with show-aliases off,
        // because the alias name contains the term.
        var vm = await LoadedVm(
            Canonical(1, "Stephen King", "Richard Bachman"),
            Alias(2, "Richard Bachman", 1, "Stephen King"),
            Canonical(3, "Margaret Atwood"));

        vm.SearchTerm = "bachman";
        var matches = vm.FilteredAuthors.Select(a => a.Name).ToList();
        Assert.Contains("Stephen King", matches);   // matched by alias rollup
        Assert.Contains("Richard Bachman", matches); // matched by literal name
        Assert.DoesNotContain("Margaret Atwood", matches);

        // Show-aliases=false + alias-name search still surfaces the canonical.
        vm.ShowAliases = false;
        var canonicalOnly = vm.FilteredAuthors.Select(a => a.Name).ToList();
        Assert.Equal(["Stephen King"], canonicalOnly);
    }

    [Fact]
    public async Task FilteredAuthors_UnusedOnly_KeepsOnlyUnusedRows()
    {
        var vm = await LoadedVm(Canonical(1, "Stephen King"), Unused(2, "Typo Name"));

        vm.UnusedOnly = true;

        var only = Assert.Single(vm.FilteredAuthors);
        Assert.Equal("Typo Name", only.Name);
    }

    [Fact]
    public async Task DeleteAsync_DispatchesDeleteAndReloads()
    {
        DeleteSucceeds();
        var vm = await LoadedVm(Unused(2, "Typo Name"));

        await vm.DeleteAsync(2);

        await _dispatcher.Received(1).Send(
            Arg.Is<DeleteAuthor>(c => c.AuthorId == 2), Arg.Any<CancellationToken>());
        await _dispatcher.Received(2).Query(Arg.Any<GetAuthorList>(), Arg.Any<CancellationToken>());
        Assert.Equal("Deleted.", vm.SuccessMessage);
        Assert.Null(vm.Error);
    }

    [Fact]
    public async Task DeleteAsync_WhenRefused_ShowsTheError()
    {
        _dispatcher.Send(Arg.Any<DeleteAuthor>(), Arg.Any<CancellationToken>())
            .Returns(AuthorAdminResult.Error("In use."));
        var vm = await LoadedVm(Unused(2, "Typo Name"));

        await vm.DeleteAsync(2);

        Assert.Equal("In use.", vm.Error);
        Assert.Null(vm.SuccessMessage);
    }

    [Fact]
    public async Task DeleteAllShownAsync_DeletesOnlyUnusedShownRows_AndReloadsOnce()
    {
        DeleteSucceeds();
        var vm = await LoadedVm(
            Canonical(1, "Stephen King"),
            Unused(2, "Typo One"),
            Unused(3, "Typo Two"),
            Unused(4, "Other Name"));
        vm.UnusedOnly = true;
        vm.SearchTerm = "typo";

        await vm.DeleteAllShownAsync();

        await _dispatcher.Received(1).Send(
            Arg.Is<DeleteAuthor>(c => c.AuthorId == 2), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(
            Arg.Is<DeleteAuthor>(c => c.AuthorId == 3), Arg.Any<CancellationToken>());
        await _dispatcher.Received(2).Send(Arg.Any<DeleteAuthor>(), Arg.Any<CancellationToken>());
        await _dispatcher.Received(2).Query(Arg.Any<GetAuthorList>(), Arg.Any<CancellationToken>());
        Assert.Equal("Deleted 2 unused authors.", vm.SuccessMessage);
        Assert.Null(vm.Error);
    }

    [Fact]
    public async Task DeleteAllShownAsync_CollectsRefusals()
    {
        _dispatcher.Send(Arg.Is<DeleteAuthor>(c => c.AuthorId == 2), Arg.Any<CancellationToken>())
            .Returns(AuthorAdminResult.Ok("Deleted."));
        _dispatcher.Send(Arg.Is<DeleteAuthor>(c => c.AuthorId == 3), Arg.Any<CancellationToken>())
            .Returns(AuthorAdminResult.Error("\"Typo Two\" is in use."));
        var vm = await LoadedVm(Unused(2, "Typo One"), Unused(3, "Typo Two"));

        await vm.DeleteAllShownAsync();

        Assert.Equal("Deleted 1 unused author.", vm.SuccessMessage);
        Assert.Equal("\"Typo Two\" is in use.", vm.Error);
    }

    [Fact]
    public async Task FilteredAuthors_EmptySearch_ReturnsAllRows()
    {
        var vm = await LoadedVm(Canonical(1, "A"), Canonical(2, "B"));

        Assert.Equal(2, vm.FilteredAuthors.Count());
        vm.SearchTerm = "   ";
        Assert.Equal(2, vm.FilteredAuthors.Count()); // whitespace ignored
    }
}
