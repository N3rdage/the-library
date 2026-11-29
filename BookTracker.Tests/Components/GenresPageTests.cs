using BookTracker.Application;
using BookTracker.Application.Genres;
using BookTracker.Web.ViewModels;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using NSubstitute;
using GenresIndex = BookTracker.Web.Components.Pages.Genres.Index;

namespace BookTracker.Tests.Components;

// The /genres page: the nested tree with work counts, delete offered only on an
// unused genre, and the add and delete dispatches. The merge targets are covered
// in GenreListViewModelTests.
[Trait("Category", TestCategories.Component)]
public class GenresPageTests : ComponentTestBase
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    public GenresPageTests()
    {
        Services.AddSingleton(_dispatcher);
        Services.AddTransient<GenreListViewModel>();
        _dispatcher.Query(Arg.Any<GetGenreList>(), Arg.Any<CancellationToken>()).Returns(new[]
        {
            new GenreListItem(1, "Fiction", null, 1, 2),
            new GenreListItem(2, "Fantasy", 1, 3, 0),
            new GenreListItem(3, "Crime", 1, 0, 0),
        });
        Render<MudPopoverProvider>();
    }

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<GenresIndex> cut, string name) =>
        cut.FindAll("[data-testid=genre-row]").Single(r => r.TextContent.Contains(name));

    [Fact]
    public void ShowsTheTree_SubGenresBeneathTheirParent_WithWorkCounts()
    {
        var cut = Render<GenresIndex>();

        var rows = cut.FindAll("[data-testid=genre-row]");
        Assert.Equal(3, rows.Count);
        Assert.Contains("Fiction", rows[0].TextContent);
        Assert.Contains("1 work", rows[0].TextContent);
        Assert.Contains("Crime", rows[1].TextContent);
        Assert.Contains("0 works", rows[1].TextContent);
        Assert.Contains("Fantasy", rows[2].TextContent);
        Assert.Contains("3 works", rows[2].TextContent);
    }

    [Fact]
    public void Delete_isOfferedOnlyOnAGenreWithNoWorksAndNoSubGenres()
    {
        var cut = Render<GenresIndex>();

        Assert.DoesNotContain(Row(cut, "Fiction").QuerySelectorAll("button"), b => b.TextContent.Trim() == "Delete");
        Assert.DoesNotContain(Row(cut, "Fantasy").QuerySelectorAll("button"), b => b.TextContent.Trim() == "Delete");
        Assert.Contains(Row(cut, "Crime").QuerySelectorAll("button"), b => b.TextContent.Trim() == "Delete");
    }

    [Fact]
    public async Task Delete_dispatchesTheCommand()
    {
        _dispatcher.Send(Arg.Any<DeleteGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Ok("Deleted \"Crime\"."));
        var cut = Render<GenresIndex>();

        await cut.InvokeAsync(() => Row(cut, "Crime").QuerySelectorAll("button")
            .Single(b => b.TextContent.Trim() == "Delete").Click());

        await _dispatcher.Received(1).Send(Arg.Is<DeleteGenre>(c => c.GenreId == 3), Arg.Any<CancellationToken>());
        Assert.Contains("Deleted \"Crime\".", cut.Find(".mud-alert").TextContent);
    }

    [Fact]
    public async Task Add_dispatchesTheTypedNameAtTheTopLevel()
    {
        _dispatcher.Send(Arg.Any<AddGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Ok("Added \"Horror\"."));
        var cut = Render<GenresIndex>();

        cut.Find("[data-testid=genre-add] input").Change("Horror");
        await cut.InvokeAsync(() => cut.FindAll("[data-testid=genre-add] button")
            .Single(b => b.TextContent.Trim() == "Add genre").Click());

        await _dispatcher.Received(1).Send(
            Arg.Is<AddGenre>(c => c.Name == "Horror" && c.ParentGenreId == null), Arg.Any<CancellationToken>());
    }
}
