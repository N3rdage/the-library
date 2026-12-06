using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Data.Models;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy;
using BookTracker.Web.ViewModels;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MudBlazor;
using NSubstitute;
using TidyIndex = BookTracker.Web.Components.Pages.Tidy.Index;

namespace BookTracker.Tests.Components;

// The /tidy page: a proposal row's fields, the accept-all confirm that names
// the count before anything is dispatched, and the start-a-run panel with the
// run history.
[Trait("Category", TestCategories.Component)]
public class TidyPageTests : ComponentTestBase
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    public TidyPageTests()
    {
        Services.AddSingleton(_dispatcher);
        Services.AddTransient<TidyViewModel>();
        Services.AddSingleton(new TidyRunPricing(Options.Create(new AIOptions())));
        _dispatcher.Query(Arg.Any<GetTidyRuns>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<TidyRunRow>());
    }

    // Only the registration: the page must not need the strategy itself.
    private void AddStrategy(TidyProposalKind kind) =>
        Services.AddSingleton(new TidyStrategyRegistration(kind));

    private static TidyRunRow Run(int id, TidyRunState state, string? stopReason = null) =>
        new(id, TidyProposalKind.BookGenres, new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc), null,
            2.00m, 50, 12, 0.42m, state, stopReason, 1200, 300, []);

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<TidyIndex> cut, string text) =>
        cut.FindAll("button").Single(b => b.TextContent.Trim() == text);

    [Fact]
    public void StartPanel_withNoStrategies_saysSo_andOffersNoStart()
    {
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<TidyProposalRow>());
        Render<MudPopoverProvider>();

        var cut = Render<TidyIndex>();

        var panel = cut.Find("[data-testid=tidy-start]");
        Assert.Contains("No tidy-up kinds are available yet.", panel.TextContent);
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() == "Start");
    }

    [Fact]
    public void StartPanel_aKindNeverRun_offersAPilotOf50Books_andStartIsEnabled()
    {
        AddStrategy(TidyProposalKind.BookGenres);
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<TidyProposalRow>());
        Render<MudPopoverProvider>();

        var cut = Render<TidyIndex>();

        Assert.Contains(cut.FindAll("input"), i => i.GetAttribute("value") == "50");
        Assert.False(Button(cut, "Start").HasAttribute("disabled"));
    }

    [Fact]
    public void StartPanel_saysTheDollarLimitIsOptional_andRunsShowTokensAndCost()
    {
        AddStrategy(TidyProposalKind.BookGenres);
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<TidyProposalRow>());
        _dispatcher.Query(Arg.Any<GetTidyRuns>(), Arg.Any<CancellationToken>())
            .Returns(new[] { Run(1, TidyRunState.Finished) });
        Render<MudPopoverProvider>();

        var cut = Render<TidyIndex>();

        Assert.Contains("Optional. Leave blank to run to the book limit.", cut.Find("[data-testid=tidy-start]").TextContent);
        Assert.Equal("1,200 in / 300 out tokens, about $0.42", cut.Find("[data-testid=tidy-run-usage]").TextContent.Trim());
    }

    [Fact]
    public async Task Start_withTheDollarLimitCleared_dispatchesNoLimit()
    {
        AddStrategy(TidyProposalKind.BookGenres);
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<TidyProposalRow>());
        Render<MudPopoverProvider>();
        var cut = Render<TidyIndex>();

        cut.FindAll("input").Single(i => i.GetAttribute("value") == "1.00").Change("");
        await cut.InvokeAsync(() => Button(cut, "Start").Click());

        await _dispatcher.Received(1).Send(
            Arg.Is<StartTidyRun>(c => c.DollarLimit == null && c.BookLimit == 50), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_withADollarLimitAndNoPrice_showsTheRefusalOnTheForm()
    {
        var ai = new AIOptions();
        ai.Prices.Clear();
        Services.AddSingleton(new TidyRunPricing(Options.Create(ai)));
        AddStrategy(TidyProposalKind.BookGenres);
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<TidyProposalRow>());
        Render<MudPopoverProvider>();
        var cut = Render<TidyIndex>();

        await cut.InvokeAsync(() => Button(cut, "Start").Click());

        await _dispatcher.DidNotReceive().Send(Arg.Any<StartTidyRun>(), Arg.Any<CancellationToken>());
        Assert.False(string.IsNullOrWhiteSpace(cut.Find("[data-testid=tidy-start]").TextContent));
        Assert.Contains("price", cut.Find("[data-testid=tidy-start]").TextContent, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RunningRun_showsItsProgress_disablesStart_andStopDispatches()
    {
        AddStrategy(TidyProposalKind.BookGenres);
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<TidyProposalRow>());
        _dispatcher.Query(Arg.Any<GetTidyRuns>(), Arg.Any<CancellationToken>())
            .Returns(new[] { Run(2, TidyRunState.Running), Run(1, TidyRunState.Stopped, "Dollar limit reached") });
        Render<MudPopoverProvider>();

        var cut = Render<TidyIndex>();

        var runs = cut.FindAll("[data-testid=tidy-run]");
        Assert.Equal(2, runs.Count);
        Assert.Contains("Running", runs[0].TextContent);
        Assert.Contains("12 of 50 books", runs[0].TextContent);
        Assert.Contains("$0.42 of $2.00", runs[0].TextContent);
        Assert.Contains("Dollar limit reached", runs[1].TextContent);
        Assert.True(Button(cut, "Start").HasAttribute("disabled"));

        await cut.InvokeAsync(() => Button(cut, "Stop").Click());

        await _dispatcher.Received(1).Send(Arg.Is<StopTidyRun>(c => c.RunId == 2), Arg.Any<CancellationToken>());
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
