using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Data.Models;
using BookTracker.Web.ViewModels;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using NSubstitute;
using TidyIndex = BookTracker.Web.Components.Pages.Tidy.Index;

namespace BookTracker.Tests.Components;

// The /tidy page: a proposal row's fields, and the accept-all confirm that
// names the count before anything is dispatched.
[Trait("Category", TestCategories.Component)]
public class TidyPageTests : ComponentTestBase
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    public TidyPageTests()
    {
        Services.AddSingleton(_dispatcher);
        Services.AddTransient<TidyViewModel>();
    }

    private static TidyProposalRow Row(int id, string label) =>
        new(id, 1, TidyProposalKind.GenreRename, $"genre:{id}", label, "Sci-Fi", "Science Fiction",
            "The name is spelled out elsewhere.", 85, TidyProposalState.Waiting,
            new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc), null);

    private (IRenderedComponent<MudDialogProvider> Dialogs, IRenderedComponent<TidyIndex> Page) RenderPage(params TidyProposalRow[] rows)
    {
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>()).Returns(rows);
        Render<MudPopoverProvider>();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<TidyIndex>();
        return (dialogs, page);
    }

    [Fact]
    public void Page_rendersARowWithItsFields()
    {
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>()).Returns(new[] { Row(1, "Sci-Fi") });
        Render<MudPopoverProvider>();

        var cut = Render<TidyIndex>();

        var row = cut.Find("[data-testid=tidy-row]");
        Assert.Contains("Sci-Fi", row.TextContent);
        Assert.Contains("Science Fiction", row.TextContent);
        Assert.Contains("The name is spelled out elsewhere.", row.TextContent);
        Assert.Contains("85%", row.TextContent);
        Assert.Contains("Genre rename", row.TextContent);
    }

    [Fact]
    public void AcceptAll_isDisabled_whenNothingShownIsWaiting()
    {
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<TidyProposalRow>());
        Render<MudPopoverProvider>();

        var cut = Render<TidyIndex>();

        Assert.True(cut.FindAll("button").Single(b => b.TextContent.Contains("Accept all shown")).HasAttribute("disabled"));
    }

    [Fact]
    public async Task AcceptAll_confirmNamesTheCount_andDispatchesOnlyAfterYes()
    {
        var (dialogs, page) = RenderPage(Row(1, "Sci-Fi"), Row(2, "Fantasy"));
        _dispatcher.Send(Arg.Any<AcceptTidyProposals>(), Arg.Any<CancellationToken>())
            .Returns(new[] { TidyDecisionResult.Success(1), TidyDecisionResult.Success(2) });

        await page.InvokeAsync(() => page.FindAll("button").Single(b => b.TextContent.Contains("Accept all shown")).Click());

        dialogs.WaitForAssertion(() => Assert.Contains("Accept 2 suggestions?", dialogs.Markup));
        await _dispatcher.DidNotReceive().Send(Arg.Any<AcceptTidyProposals>(), Arg.Any<CancellationToken>());

        await dialogs.InvokeAsync(() => dialogs.FindAll("button").Single(b => b.TextContent.Contains("Accept all") && !b.TextContent.Contains("shown")).Click());

        await dialogs.WaitForAssertionAsync(() => _dispatcher.Received(1).Send(
            Arg.Is<AcceptTidyProposals>(c => c.Ids.SequenceEqual(new[] { 1, 2 })), Arg.Any<CancellationToken>()));
    }
}
