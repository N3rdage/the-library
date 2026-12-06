using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Data;
using BookTracker.Data.Models;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy;
using BookTracker.Web.ViewModels;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.ViewModels;

// Unit tests for the /tidy VM: the default filter, re-querying on a filter
// change, accept and reject, "accept all shown" with a partial failure, and
// starting, stopping and refreshing tidy-up runs.
[Trait("Category", TestCategories.Unit)]
public class TidyViewModelTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly AIOptions _ai = new();

    private static TidyProposalRow Row(
        int id,
        TidyProposalKind kind = TidyProposalKind.BookGenres,
        TidyProposalState state = TidyProposalState.Waiting) =>
        new(id, 1, kind, $"book:{id}", $"Book {id}", "Science Fiction", "Space Opera", "A reason.", 70,
            state, new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc), null);

    private void StubRows(params TidyProposalRow[] rows) =>
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>()).Returns(rows);

    private async Task<TidyViewModel> LoadedVm(params TidyProposalRow[] rows)
    {
        StubRows(rows);
        var vm = new TidyViewModel(_dispatcher, [], new TidyRunPricing(Options.Create(_ai)));
        await vm.LoadAsync();
        return vm;
    }

    [Fact]
    public async Task LoadAsync_queriesWaitingOfAllKinds_byDefault()
    {
        var vm = await LoadedVm(Row(1), Row(2));

        Assert.True(vm.Loaded);
        Assert.Equal([1, 2], vm.Rows.Select(r => r.Id));
        await _dispatcher.Received(1).Query(
            Arg.Is<GetTidyProposals>(q => q.Kind == null && q.State == TidyProposalState.Waiting),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetKindAsync_requeriesWithTheKind_andKeepsTheState()
    {
        var vm = await LoadedVm(Row(1));

        await vm.SetKindAsync(TidyProposalKind.Cover);

        Assert.Equal(TidyProposalKind.Cover, vm.KindFilter);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetTidyProposals>(q => q.Kind == TidyProposalKind.Cover && q.State == TidyProposalState.Waiting),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetStateAsync_requeriesWithTheState_andNullMeansAll()
    {
        var vm = await LoadedVm(Row(1));

        await vm.SetStateAsync(null);

        Assert.Null(vm.StateFilter);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetTidyProposals>(q => q.Kind == null && q.State == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetKindAsync_clearsRowErrors()
    {
        var vm = await LoadedVm(Row(1));
        _dispatcher.Send(Arg.Any<AcceptTidyProposal>(), Arg.Any<CancellationToken>())
            .Returns(TidyDecisionResult.Failure(1, "No."));
        await vm.AcceptAsync(1);

        await vm.SetKindAsync(TidyProposalKind.Cover);

        Assert.Empty(vm.RowErrors);
    }

    [Fact]
    public async Task AcceptAsync_success_reloadsTheList()
    {
        var vm = await LoadedVm(Row(1), Row(2));
        _dispatcher.Send(Arg.Any<AcceptTidyProposal>(), Arg.Any<CancellationToken>())
            .Returns(TidyDecisionResult.Success(1));
        StubRows(Row(2));

        await vm.AcceptAsync(1);

        Assert.Equal([2], vm.Rows.Select(r => r.Id));
        Assert.Empty(vm.RowErrors);
        await _dispatcher.Received(1).Send(Arg.Is<AcceptTidyProposal>(c => c.Id == 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AcceptAsync_failure_showsTheErrorOnThatRow_andTheRowStays()
    {
        var vm = await LoadedVm(Row(1), Row(2));
        _dispatcher.Send(Arg.Any<AcceptTidyProposal>(), Arg.Any<CancellationToken>())
            .Returns(TidyDecisionResult.Failure(1, "The change could not be applied."));

        await vm.AcceptAsync(1);

        Assert.Equal([1, 2], vm.Rows.Select(r => r.Id));
        Assert.Equal("The change could not be applied.", vm.RowErrors[1]);
        Assert.False(vm.RowErrors.ContainsKey(2));
        await _dispatcher.Received(1).Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AcceptAsync_proposalGone_showsTheMessage_andReloads()
    {
        var vm = await LoadedVm(Row(1));
        _dispatcher.Send(Arg.Any<AcceptTidyProposal>(), Arg.Any<CancellationToken>())
            .Throws(new NotFoundException("Tidy-up proposal 1 not found."));
        StubRows();

        await vm.AcceptAsync(1);

        Assert.Equal("Tidy-up proposal 1 not found.", vm.Error);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public async Task RejectAsync_success_reloadsTheList()
    {
        var vm = await LoadedVm(Row(1), Row(2));
        _dispatcher.Send(Arg.Any<RejectTidyProposal>(), Arg.Any<CancellationToken>())
            .Returns(TidyDecisionResult.Success(2));
        StubRows(Row(1));

        await vm.RejectAsync(2);

        Assert.Equal([1], vm.Rows.Select(r => r.Id));
        await _dispatcher.Received(1).Send(Arg.Is<RejectTidyProposal>(c => c.Id == 2), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RejectAsync_failure_showsTheErrorOnThatRow()
    {
        var vm = await LoadedVm(Row(1));
        _dispatcher.Send(Arg.Any<RejectTidyProposal>(), Arg.Any<CancellationToken>())
            .Returns(TidyDecisionResult.Failure(1, "This proposal has already been accepted."));

        await vm.RejectAsync(1);

        Assert.Equal("This proposal has already been accepted.", vm.RowErrors[1]);
        Assert.Single(vm.Rows);
    }

    [Fact]
    public async Task AcceptAllShownAsync_dispatchesExactlyTheWaitingIdsShown()
    {
        var vm = await LoadedVm(Row(1), Row(2, state: TidyProposalState.Rejected), Row(3));
        _dispatcher.Send(Arg.Any<AcceptTidyProposals>(), Arg.Any<CancellationToken>())
            .Returns(new[] { TidyDecisionResult.Success(1), TidyDecisionResult.Success(3) });
        StubRows(Row(2, state: TidyProposalState.Rejected));

        var accepted = await vm.AcceptAllShownAsync();

        Assert.Equal(2, accepted);
        await _dispatcher.Received(1).Send(
            Arg.Is<AcceptTidyProposals>(c => c.Ids.SequenceEqual(new[] { 1, 3 })), Arg.Any<CancellationToken>());
        Assert.Empty(vm.RowErrors);
    }

    [Fact]
    public async Task AcceptAllShownAsync_partialFailure_showsErrorsForTheFailedRowsOnly()
    {
        var vm = await LoadedVm(Row(1), Row(2), Row(3));
        _dispatcher.Send(Arg.Any<AcceptTidyProposals>(), Arg.Any<CancellationToken>())
            .Returns(new[]
            {
                TidyDecisionResult.Success(1),
                TidyDecisionResult.Failure(2, "The change could not be applied."),
                TidyDecisionResult.Success(3),
            });
        StubRows(Row(2));

        var accepted = await vm.AcceptAllShownAsync();

        Assert.Equal(2, accepted);
        Assert.Equal([2], vm.Rows.Select(r => r.Id));
        Assert.Equal([2], vm.RowErrors.Keys);
        Assert.Equal("The change could not be applied.", vm.RowErrors[2]);
    }

    [Fact]
    public async Task AcceptAllShownAsync_nothingWaiting_dispatchesNothing()
    {
        var vm = await LoadedVm(Row(1, state: TidyProposalState.Accepted));

        var accepted = await vm.AcceptAllShownAsync();

        Assert.Equal(0, accepted);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AcceptTidyProposals>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AcceptAllShown_waitsForASingleDecisionInFlight()
    {
        var vm = await LoadedVm(Row(1), Row(2));
        var pending = new TaskCompletionSource<TidyDecisionResult>();
        _dispatcher.Send(Arg.Any<AcceptTidyProposal>(), Arg.Any<CancellationToken>()).Returns(pending.Task);

        var deciding = vm.AcceptAsync(1);

        Assert.False(vm.CanAcceptAll);
        Assert.Equal(0, await vm.AcceptAllShownAsync());
        await _dispatcher.DidNotReceive().Send(Arg.Any<AcceptTidyProposals>(), Arg.Any<CancellationToken>());

        pending.SetResult(TidyDecisionResult.Success(1));
        await deciding;
        Assert.True(vm.CanAcceptAll);
    }

    // ─── Runs ─────────────────────────────────────────────────────────

    private static TidyRunRow Run(
        int id,
        TidyProposalKind kind = TidyProposalKind.BookGenres,
        TidyRunState state = TidyRunState.Finished,
        decimal? dollarLimit = 2.00m,
        int bookLimit = 200) =>
        new(id, kind, new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc), null, dollarLimit, bookLimit,
            12, 0.004215m, state, state == TidyRunState.Stopped ? "Dollar limit reached" : null, 1200, 300, []);

    private void StubRuns(params TidyRunRow[] runs) =>
        _dispatcher.Query(Arg.Any<GetTidyRuns>(), Arg.Any<CancellationToken>()).Returns(runs);

    private async Task<TidyViewModel> RunsVm(TidyProposalKind[] kinds, params TidyRunRow[] runs)
    {
        StubRuns(runs);
        var vm = new TidyViewModel(
            _dispatcher, kinds.Select(k => new TidyStrategyRegistration(k)).ToList(), new TidyRunPricing(Options.Create(_ai)));
        await vm.LoadRunsAsync();
        return vm;
    }

    [Fact]
    public async Task LoadRuns_withNoStrategies_offersNothingToStart()
    {
        var vm = await RunsVm([], Run(1));

        Assert.Empty(vm.AvailableKinds);
        Assert.Null(vm.StartKind);
        Assert.False(vm.CanStart);
        Assert.Equal([1], vm.Runs.Select(r => r.Id));
    }

    [Fact]
    public async Task LoadRuns_aKindNeverRun_defaultsToAPilotOf50Books()
    {
        var vm = await RunsVm([TidyProposalKind.Cover, TidyProposalKind.BookGenres], Run(1, TidyProposalKind.GenreMerge));

        Assert.Equal([TidyProposalKind.BookGenres, TidyProposalKind.Cover], vm.AvailableKinds);
        Assert.Equal(TidyProposalKind.BookGenres, vm.StartKind);
        Assert.Equal(50, vm.StartBookLimit);
        Assert.Equal(1.00m, vm.StartDollarLimit);
        Assert.True(vm.CanStart);
    }

    [Fact]
    public async Task SetStartKind_aKindThatHasRun_offersItsLastRunsLimits()
    {
        var vm = await RunsVm(
            [TidyProposalKind.BookGenres, TidyProposalKind.Cover],
            Run(3, TidyProposalKind.Cover, dollarLimit: 5.00m, bookLimit: 400),
            Run(2, TidyProposalKind.Cover, dollarLimit: 1.00m, bookLimit: 50));

        vm.SetStartKind(TidyProposalKind.Cover);

        Assert.Equal((400, 5.00m), (vm.StartBookLimit, vm.StartDollarLimit));
    }

    [Fact]
    public async Task StartRun_dispatchesTheKindAndLimits_andReloadsTheRuns()
    {
        var vm = await RunsVm([TidyProposalKind.BookGenres]);
        vm.StartDollarLimit = 3.50m;
        vm.StartBookLimit = 20;
        StubRuns(Run(9, state: TidyRunState.Running));

        await vm.StartRunAsync();

        await _dispatcher.Received(1).Send(
            Arg.Is<StartTidyRun>(c => c.Kind == TidyProposalKind.BookGenres && c.DollarLimit == 3.50m && c.BookLimit == 20),
            Arg.Any<CancellationToken>());
        Assert.True(vm.RunInProgress);
        Assert.False(vm.CanStart);
    }

    [Fact]
    public async Task SetStartKind_aKindWhoseLastRunHadNoDollarLimit_offersNone()
    {
        var vm = await RunsVm([TidyProposalKind.Cover], Run(3, TidyProposalKind.Cover, dollarLimit: null, bookLimit: 400));

        vm.SetStartKind(TidyProposalKind.Cover);

        Assert.Null(vm.StartDollarLimit);
    }

    [Fact]
    public async Task StartRun_withNoDollarLimit_dispatchesANullLimit_evenWithNoPrices()
    {
        _ai.Prices.Clear();
        var vm = await RunsVm([TidyProposalKind.BookGenres]);
        vm.StartDollarLimit = null;

        await vm.StartRunAsync();

        await _dispatcher.Received(1).Send(
            Arg.Is<StartTidyRun>(c => c.DollarLimit == null && c.BookLimit == 50), Arg.Any<CancellationToken>());
        Assert.Null(vm.RunError);
    }

    [Fact]
    public async Task StartRun_withADollarLimit_andAnUnpricedModel_isRefusedBeforeDispatch()
    {
        _ai.Prices.Clear();
        _ai.Prices["claude-opus-4-6"] = new(5.00m, 25.00m);
        var vm = await RunsVm([TidyProposalKind.BookGenres]);

        await vm.StartRunAsync();

        Assert.Equal(
            "No price in AI:Prices for claude-sonnet-4-6, so a dollar limit cannot be kept. Leave the dollar limit blank to run to the book limit.",
            vm.RunError);
        await _dispatcher.DidNotReceive().Send(Arg.Any<StartTidyRun>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LoadRuns_carriesTheRunsTokensAndUnpricedModels_pricedWithTheConfiguredPrices()
    {
        var vm = await RunsVm([], Run(1) with { UnpricedModels = ["gpt-4o-mini"] });

        var run = Assert.Single(vm.Runs);
        Assert.Equal((1200L, 300L), (run.InputTokens, run.OutputTokens));
        Assert.Equal(["gpt-4o-mini"], run.UnpricedModels);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetTidyRuns>(q => q.Prices.ContainsKey("claude-sonnet-4-6")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartRun_whileARunIsRunning_dispatchesNothing()
    {
        var vm = await RunsVm([TidyProposalKind.BookGenres], Run(9, state: TidyRunState.Running));

        await vm.StartRunAsync();

        Assert.False(vm.CanStart);
        await _dispatcher.DidNotReceive().Send(Arg.Any<StartTidyRun>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartRun_refused_showsTheReasonOnTheRunsPanel()
    {
        var vm = await RunsVm([TidyProposalKind.BookGenres]);
        _dispatcher.Send(Arg.Any<StartTidyRun>(), Arg.Any<CancellationToken>())
            .Throws(new DomainRuleException("A tidy-up run is already running; stop it or let it end first."));

        await vm.StartRunAsync();

        Assert.Equal("A tidy-up run is already running; stop it or let it end first.", vm.RunError);
        Assert.Null(vm.Error);
    }

    [Fact]
    public async Task StopRun_dispatchesTheStop_andReloadsTheRuns()
    {
        var vm = await RunsVm([TidyProposalKind.BookGenres], Run(9, state: TidyRunState.Running));
        StubRuns(Run(9, state: TidyRunState.Stopped));

        await vm.StopRunAsync(9);

        await _dispatcher.Received(1).Send(Arg.Is<StopTidyRun>(c => c.RunId == 9), Arg.Any<CancellationToken>());
        Assert.False(vm.RunInProgress);
        Assert.Null(vm.RunError);
    }

    [Fact]
    public async Task RefreshRuns_whenTheRunEnds_reloadsTheProposals()
    {
        var vm = await RunsVm([TidyProposalKind.BookGenres], Run(9, state: TidyRunState.Running));
        StubRows(Row(1));

        await vm.RefreshRunsAsync();
        await _dispatcher.DidNotReceive().Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>());

        StubRuns(Run(9, state: TidyRunState.Finished));
        await vm.RefreshRunsAsync();

        Assert.Equal([1], vm.Rows.Select(r => r.Id));
    }

    [Fact]
    public void UsageLabel_wordsTokensAndCost_likeTheAssistantLine()
    {
        var run = Run(1) with { InputTokens = 1234, OutputTokens = 567, SpentUsd = 0.42m };

        Assert.Equal("1,234 in / 567 out tokens, about $0.42", TidyViewModel.UsageLabel(run));
        Assert.Equal("1,234 in / 567 out tokens, about $0.42 (not priced: model-a, model-b)",
            TidyViewModel.UsageLabel(run with { UnpricedModels = ["model-a", "model-b"] }));
        Assert.Equal("1,234 in / 567 out tokens, not priced: model-a",
            TidyViewModel.UsageLabel(run with { SpentUsd = 0m, UnpricedModels = ["model-a"] }));
    }

    [Fact]
    public async Task SetStartKind_carriesANullDollarLimitOver_andOffersTheFirstLimitToANewKind()
    {
        var vm = await RunsVm([TidyProposalKind.BookGenres, TidyProposalKind.Cover],
            Run(1, TidyProposalKind.BookGenres, dollarLimit: null));

        vm.SetStartKind(TidyProposalKind.BookGenres);
        Assert.Null(vm.StartDollarLimit);

        vm.SetStartKind(TidyProposalKind.Cover);
        Assert.Equal(TidyRunDefaults.FirstDollarLimit, vm.StartDollarLimit);
    }

    [Fact]
    public void RunLabels_showProgressAndSpend()
    {
        var run = Run(1, dollarLimit: 2.00m, bookLimit: 50);

        Assert.Equal("12 of 50 books", TidyViewModel.BooksLabel(run));
        Assert.Equal("$0.0042 of $2.00", TidyViewModel.SpendLabel(run));
        Assert.Equal("$1.20 of $2.00", TidyViewModel.SpendLabel(run with { SpentUsd = 1.2m }));
        Assert.Equal("$0.0042, no limit", TidyViewModel.SpendLabel(run with { DollarLimit = null }));
        Assert.Equal("Stopped", TidyViewModel.RunStateLabel(TidyRunState.Stopped));
    }

    [Fact]
    public void Labels_areReadable()
    {
        Assert.Equal("Book genres", TidyViewModel.KindLabel(TidyProposalKind.BookGenres));
        Assert.Equal("Genre merge", TidyViewModel.KindLabel(TidyProposalKind.GenreMerge));
        Assert.Equal("Genre rename", TidyViewModel.KindLabel(TidyProposalKind.GenreRename));
        Assert.Equal("Missing works", TidyViewModel.KindLabel(TidyProposalKind.MissingWorks));
        Assert.Equal("Cover", TidyViewModel.KindLabel(TidyProposalKind.Cover));
        Assert.Equal("70%", TidyViewModel.ConfidenceLabel(70));
    }
}
