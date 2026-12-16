using BookTracker.Application;
using BookTracker.Application.Books;
using NSubstitute;
using BookTracker.Data.Models;
using BookTracker.Web.ViewModels;

namespace BookTracker.Tests.ViewModels;

// Pure unit tests for the URL-backed filter state (PR1). ToQueryParameters /
// ApplyQueryParameters never touch the DbContext, so the VM is constructed with
// a null factory — these stay container-free and fast.
[Trait("Category", TestCategories.Unit)]
public class BookListViewModelQueryStateTests
{
    private static BookListViewModel NewVm() => new(null!);

    [Fact]
    public void ToQueryParameters_OmitsDefaults()
    {
        var vm = NewVm(); // all defaults: Author grouping, page 1, no filters.

        var q = vm.ToQueryParameters();

        // Defaults are omitted entirely so the URL stays clean (/books).
        Assert.Null(q["q"]);
        Assert.Null(q["group"]);   // Author is the default grouping
        Assert.Null(q["category"]);
        Assert.Null(q["genre"]);
        Assert.Null(q["tag"]);
        Assert.Null(q["series"]);
        Assert.Null(q["status"]);
        Assert.Null(q["author"]);
        Assert.Null(q["page"]);    // page 1 is the default
    }

    [Fact]
    public void ToQueryParameters_EmitsSetFilters()
    {
        var vm = NewVm();
        vm.SearchTerm = "  dune  ";          // trimmed on serialise
        vm.SelectedGroupBy = LibraryGroupBy.Genre;
        vm.SelectedCategory = "Fiction";
        vm.SelectedGenreId = 7;
        vm.SelectedTagId = 3;
        vm.SelectedSeriesId = 11;
        vm.SelectedStatus = BookStatus.Unread;
        vm.SelectedAuthor = " Herbert ";
        vm.CurrentPage = 4;

        var q = vm.ToQueryParameters();

        Assert.Equal("dune", q["q"]);
        Assert.Equal("Genre", q["group"]);
        Assert.Equal("Fiction", q["category"]);
        Assert.Equal(7, q["genre"]);
        Assert.Equal(3, q["tag"]);
        Assert.Equal(11, q["series"]);
        Assert.Equal("Unread", q["status"]);
        Assert.Equal("Herbert", q["author"]);
        Assert.Equal(4, q["page"]);
    }

    [Fact]
    public void ToQueryParameters_EmitsUncategorisedSentinels()
    {
        // -1 (the "(no genre)" / "(no series)" buckets) must survive to the URL;
        // only 0 (= All) is treated as a default and omitted.
        var vm = NewVm();
        vm.SelectedGenreId = -1;
        vm.SelectedSeriesId = -1;

        var q = vm.ToQueryParameters();

        Assert.Equal(-1, q["genre"]);
        Assert.Equal(-1, q["series"]);
    }

    [Fact]
    public void ApplyQueryParameters_HydratesFields()
    {
        var vm = NewVm();

        vm.ApplyQueryParameters(
            q: "dune", group: "Genre", category: "NonFiction",
            genre: 7, tag: 3, series: 11, status: "Reading", author: "Herbert", page: 4);

        Assert.Equal("dune", vm.SearchTerm);
        Assert.Equal(LibraryGroupBy.Genre, vm.SelectedGroupBy);
        Assert.Equal("NonFiction", vm.SelectedCategory);
        Assert.Equal(7, vm.SelectedGenreId);
        Assert.Equal(3, vm.SelectedTagId);
        Assert.Equal(11, vm.SelectedSeriesId);
        Assert.Equal(BookStatus.Reading, vm.SelectedStatus);
        Assert.Equal("Herbert", vm.SelectedAuthor);
        Assert.Equal(4, vm.CurrentPage);
    }

    [Fact]
    public void ApplyQueryParameters_AcceptsUncategorisedSentinels()
    {
        var vm = NewVm();

        vm.ApplyQueryParameters(
            q: null, group: null, category: null,
            genre: -1, tag: null, series: -1, status: null, author: null, page: null);

        Assert.Equal(-1, vm.SelectedGenreId);
        Assert.Equal(-1, vm.SelectedSeriesId);
    }

    [Fact]
    public void ApplyQueryParameters_FallsBackToDefaultsForAbsentOrJunk()
    {
        var vm = NewVm();

        // Absent params + an unparseable status + the RETIRED "Collection"
        // grouping (TODO #53c) all degrade to defaults rather than throwing,
        // so an old `?group=Collection` bookmark lands on the Author default
        // instead of erroring. Round-tripping an omitted value is lossless.
        vm.ApplyQueryParameters(
            q: null, group: "Collection", category: null,
            genre: null, tag: null, series: null, status: "Bogus", author: null, page: 0);

        Assert.Equal("", vm.SearchTerm);
        Assert.Equal(LibraryGroupBy.Author, vm.SelectedGroupBy);
        Assert.Equal("", vm.SelectedCategory);
        Assert.Equal(0, vm.SelectedGenreId);
        Assert.Equal(0, vm.SelectedTagId);
        Assert.Equal(0, vm.SelectedSeriesId);
        Assert.Null(vm.SelectedStatus);
        Assert.Equal("", vm.SelectedAuthor);
        Assert.Equal(1, vm.CurrentPage);
    }

    [Fact]
    public void BuildGroupDrillParameters_SwitchesToFlatListExplicitly()
    {
        // Regression guard for the group=null bug: the drill must emit the
        // explicit "None" token, NOT omit `group` — an omitted group hydrates
        // back to the Author default and lands on a grouped view, not the flat
        // list the drill is supposed to produce.
        var vm = NewVm();
        vm.SelectedGroupBy = LibraryGroupBy.Author;
        vm.CurrentPage = 3;

        var q = vm.BuildGroupDrillParameters(new GroupRow("42", "Stephen King", 7));

        Assert.Equal(LibraryGroupBy.None.ToString(), q["group"]);
        Assert.Null(q["page"]); // paging reset
        Assert.Equal("Stephen King", q["author"]); // author keyed by (unique) canonical name
    }

    [Fact]
    public void BuildGroupDrillParameters_VariousAuthorsGroup_PinsTheRuleAndKeepsTheSearch()
    {
        var vm = NewVm();
        vm.SelectedGroupBy = LibraryGroupBy.Author;
        vm.SearchTerm = "Vampires";
        vm.SelectedAuthor = "Someone";

        var q = vm.BuildGroupDrillParameters(
            new GroupRow(GroupRow.VariousKey, GroupRow.VariousLabel, 1));

        Assert.Equal(LibraryGroupBy.None.ToString(), q["group"]);
        Assert.Null(q["author"]);
        Assert.Equal(true, q["various"]);
        Assert.Equal("Vampires", q["q"]);

        var rehydrated = NewVm();
        rehydrated.ApplyQueryParameters(null, null, null, null, null, null, null, null, null, various: true);
        Assert.True(rehydrated.SelectedVariousAuthors);
    }

    [Fact]
    public void BuildGroupDrillParameters_GenreGroup_KeysByGenreId()
    {
        var vm = NewVm();
        vm.SelectedGroupBy = LibraryGroupBy.Genre;

        var q = vm.BuildGroupDrillParameters(new GroupRow("8", "Horror", 5));

        Assert.Equal(LibraryGroupBy.None.ToString(), q["group"]);
        Assert.Equal(8, q["genre"]);
    }

    [Fact]
    public void BuildGroupDrillParameters_NoGenreBucket_MapsToMinusOneSentinel()
    {
        var vm = NewVm();
        vm.SelectedGroupBy = LibraryGroupBy.Genre;

        var q = vm.BuildGroupDrillParameters(
            new GroupRow(GroupRow.NoneKey, "(no genre)", 3));

        Assert.Equal(-1, q["genre"]);
    }

    [Theory]
    [InlineData("plague", LibraryGroupBy.None, "Fiction", 12, 5, 8, BookStatus.Read, "Camus", 2)]
    [InlineData("", LibraryGroupBy.Author, "", 0, 0, 0, null, "", 1)]
    // Series-filtered flat list — the canonical "view a series" path after the
    // grouped Series view was retired (TODO #53c).
    [InlineData("x", LibraryGroupBy.None, "NonFiction", 0, 9, 4, BookStatus.Reference, "", 3)]
    [InlineData("", LibraryGroupBy.Genre, "", -1, 0, -1, null, "", 1)] // uncategorised sentinels
    public void RoundTrip_SerialiseThenHydrate_PreservesState(
        string term, LibraryGroupBy group, string category,
        int genreId, int tagId, int seriesId, BookStatus? status, string author, int page)
    {
        var source = NewVm();
        source.SearchTerm = term;
        source.SelectedGroupBy = group;
        source.SelectedCategory = category;
        source.SelectedGenreId = genreId;
        source.SelectedTagId = tagId;
        source.SelectedSeriesId = seriesId;
        source.SelectedStatus = status;
        source.SelectedAuthor = author;
        source.CurrentPage = page;

        var q = source.ToQueryParameters();

        // Feed the serialised values back through the parser, mimicking what the
        // page does after a NavigateTo round-trips through the query string.
        var rehydrated = NewVm();
        rehydrated.ApplyQueryParameters(
            q: (string?)q["q"],
            group: (string?)q["group"],
            category: (string?)q["category"],
            genre: (int?)q["genre"],
            tag: (int?)q["tag"],
            series: (int?)q["series"],
            status: (string?)q["status"],
            author: (string?)q["author"],
            page: (int?)q["page"]);

        Assert.Equal(term, rehydrated.SearchTerm);
        Assert.Equal(group, rehydrated.SelectedGroupBy);
        Assert.Equal(category, rehydrated.SelectedCategory);
        Assert.Equal(genreId, rehydrated.SelectedGenreId);
        Assert.Equal(tagId, rehydrated.SelectedTagId);
        Assert.Equal(seriesId, rehydrated.SelectedSeriesId);
        Assert.Equal(status, rehydrated.SelectedStatus);
        Assert.Equal(author, rehydrated.SelectedAuthor);
        Assert.Equal(page, rehydrated.CurrentPage);
    }

    [Fact]
    public void Removed_isOmittedWhenOff_andRoundTripsWhenOn()
    {
        var vm = NewVm();
        Assert.Null(vm.ToQueryParameters()["removed"]);

        vm.ShowRemoved = true;
        var q = vm.ToQueryParameters();
        Assert.Equal(true, q["removed"]);

        var rehydrated = NewVm();
        rehydrated.ApplyQueryParameters(
            q: null, group: null, category: null, genre: null, tag: null,
            series: null, status: null, author: null, page: null, removed: (bool?)q["removed"]);
        Assert.True(rehydrated.ShowRemoved);

        // An absent param clears it, which is how the Clear button resets the view.
        rehydrated.ApplyQueryParameters(null, null, null, null, null, null, null, null, null);
        Assert.False(rehydrated.ShowRemoved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadBooks_passesTheRemovedFilterToTheQuery(bool showRemoved)
    {
        var dispatcher = Substitute.For<IDispatcher>();
        dispatcher.Query(Arg.Any<GetLibraryBooks>(), Arg.Any<CancellationToken>())
            .Returns(new LibraryBooksResult([], 0, 1, 1));
        var vm = new BookListViewModel(dispatcher) { ShowRemoved = showRemoved };

        await vm.LoadBooksAsync();

        await dispatcher.Received(1).Query(
            Arg.Is<GetLibraryBooks>(g => g.Filter.ShowRemoved == showRemoved),
            Arg.Any<CancellationToken>());
    }
}
