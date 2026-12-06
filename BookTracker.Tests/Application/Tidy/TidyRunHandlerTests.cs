using BookTracker.Application;
using BookTracker.Application.Ai;
using BookTracker.Application.Tidy;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests.Application.Tidy;

// Integration tests for the tidy-up run commands and queries: starting one at
// a time, stopping by hand, the runner's progress and end, the restart sweep,
// the running-run lookup and the spend counted from the run's own usage rows.
// The entity rules are covered by TidyRunTests.
[Trait("Category", TestCategories.Integration)]
public class TidyRunHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private static readonly DateTime Started = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);

    private static readonly Dictionary<string, AiModelPrice> Prices = new(StringComparer.OrdinalIgnoreCase)
    {
        ["claude-sonnet-4-6"] = new(3.00m, 15.00m),
        ["gpt-4o"] = new(2.50m, 10.00m),
    };

    private async Task<int> SeedRunAsync(
        TidyRunState state = TidyRunState.Running, DateTime? startedAt = null, string? stopReason = null)
    {
        await using var db = _factory.CreateDbContext();
        var run = new TidyRun(
            TidyProposalKind.BookGenres, startedAt ?? Started, 2.00m, 50, state,
            finishedAt: state == TidyRunState.Running ? null : Started.AddMinutes(5), stopReason: stopReason);
        db.TidyRuns.Add(run);
        await db.SaveChangesAsync();
        return run.Id;
    }

    private async Task<TidyRun> LoadAsync(int id)
    {
        await using var db = _factory.CreateDbContext();
        return await db.TidyRuns.AsNoTracking().SingleAsync(r => r.Id == id);
    }

    private async Task SeedUsageAsync(int? runId, string model, int input, int output)
    {
        await using var db = _factory.CreateDbContext();
        db.AiUsages.Add(new AiUsage
        {
            OccurredAt = Started, Provider = "Anthropic", Model = model, Operation = "SuggestGenres",
            InputTokens = input, OutputTokens = output, TidyRunId = runId,
        });
        await db.SaveChangesAsync();
    }

    private Task<bool> EndAsync(int id, TidyRunState outcome, string? reason = null) =>
        new EndTidyRunHandler(_factory).HandleAsync(new EndTidyRun(id, outcome, reason));

    private Task RecordProgressAsync(int runId, int bookId, decimal spentUsd) =>
        new RecordTidyRunProgressHandler(_factory).HandleAsync(new RecordTidyRunProgress(runId, bookId, spentUsd));

    // ─── StartTidyRun ─────────────────────────────────────────────────

    [Fact]
    public async Task Start_storesARunningRun_withTheLimits()
    {
        var before = DateTime.UtcNow;

        var id = await new StartTidyRunHandler(_factory).HandleAsync(new StartTidyRun(TidyProposalKind.Cover, 3.50m, 50));

        var run = await LoadAsync(id);
        Assert.Equal((TidyProposalKind.Cover, TidyRunState.Running, 3.50m, 50), (run.Kind, run.State, run.DollarLimit, run.BookLimit));
        Assert.InRange(run.StartedAt, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task Start_withNoDollarLimit_storesARunWithNone()
    {
        var id = await new StartTidyRunHandler(_factory).HandleAsync(new StartTidyRun(TidyProposalKind.Cover, null, 50));

        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Running, (decimal?)null, 50), (run.State, run.DollarLimit, run.BookLimit));
    }

    [Fact]
    public async Task Start_whileARunIsRunning_isRefused()
    {
        await SeedRunAsync();

        await Assert.ThrowsAsync<DomainRuleException>(() =>
            new StartTidyRunHandler(_factory).HandleAsync(new StartTidyRun(TidyProposalKind.Cover, 1m, 50)));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(1, await db.TidyRuns.CountAsync());
    }

    [Fact]
    public async Task Start_afterEarlierRunsEnded_isAllowed()
    {
        await SeedRunAsync(TidyRunState.Finished);
        await SeedRunAsync(TidyRunState.Failed, stopReason: "Boom");

        var id = await new StartTidyRunHandler(_factory).HandleAsync(new StartTidyRun(TidyProposalKind.Cover, 1m, 50));

        Assert.Equal(TidyRunState.Running, (await LoadAsync(id)).State);
    }

    [Fact]
    public async Task Start_withABadLimit_isRefused()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            new StartTidyRunHandler(_factory).HandleAsync(new StartTidyRun(TidyProposalKind.Cover, 0m, 50)));
    }

    // ─── StopTidyRun ──────────────────────────────────────────────────

    [Fact]
    public async Task Stop_marksTheRunStoppedByHand()
    {
        var id = await SeedRunAsync();

        await new StopTidyRunHandler(_factory).HandleAsync(new StopTidyRun(id));

        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Stopped, "Stopped by hand"), (run.State, run.StopReason));
        Assert.NotNull(run.FinishedAt);
    }

    [Fact]
    public async Task Stop_aRunAlreadyEnded_isRefused_andUnknownIsNotFound()
    {
        var id = await SeedRunAsync(TidyRunState.Finished);

        await Assert.ThrowsAsync<DomainRuleException>(() => new StopTidyRunHandler(_factory).HandleAsync(new StopTidyRun(id)));
        await Assert.ThrowsAsync<NotFoundException>(() => new StopTidyRunHandler(_factory).HandleAsync(new StopTidyRun(404)));
    }

    // ─── RecordTidyRunProgress / GetTidyRunExaminedBookIds / EndTidyRun ─

    [Fact]
    public async Task RecordProgress_recordsTheBook_countsIt_andStoresTheSpend()
    {
        var id = await SeedRunAsync();

        await RecordProgressAsync(id, 17, 0.012345m);

        var run = await LoadAsync(id);
        Assert.Equal((1, 0.012345m), (run.BooksExamined, run.SpentUsd));
        await using var db = _factory.CreateDbContext();
        var row = await db.TidyRunExaminedBooks.AsNoTracking().SingleAsync();
        Assert.Equal((id, 17), (row.TidyRunId, row.BookId));
    }

    [Fact]
    public async Task RecordProgress_theSameBookTwice_countsItOnce_andUpdatesTheSpend()
    {
        var id = await SeedRunAsync();

        await RecordProgressAsync(id, 17, 0.01m);
        await RecordProgressAsync(id, 17, 0.02m);

        var run = await LoadAsync(id);
        Assert.Equal((1, 0.02m), (run.BooksExamined, run.SpentUsd));
        await using var db = _factory.CreateDbContext();
        Assert.Equal(1, await db.TidyRunExaminedBooks.CountAsync());
    }

    [Fact]
    public async Task RecordProgress_withNoSuchRun_isNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => RecordProgressAsync(404, 17, 0.01m));
    }

    [Fact]
    public async Task GetExaminedBookIds_returnsTheRunsOwnIds_only()
    {
        var id = await SeedRunAsync();
        var other = await SeedRunAsync(TidyRunState.Finished, startedAt: Started.AddHours(-1));
        await RecordProgressAsync(id, 3, 0.01m);
        await RecordProgressAsync(id, 9, 0.02m);
        await RecordProgressAsync(other, 5, 0.01m);

        var handler = new GetTidyRunExaminedBookIdsHandler(_factory);

        Assert.Equal([3, 9], (await handler.HandleAsync(new GetTidyRunExaminedBookIds(id))).Order());
        Assert.Equal([5], await handler.HandleAsync(new GetTidyRunExaminedBookIds(other)));
        Assert.Empty(await handler.HandleAsync(new GetTidyRunExaminedBookIds(404)));
    }

    [Theory]
    [InlineData(TidyRunState.Finished, null)]
    [InlineData(TidyRunState.Stopped, "Book limit reached")]
    [InlineData(TidyRunState.Failed, "The provider timed out.")]
    public async Task End_endsARunningRun_asAsked(TidyRunState outcome, string? reason)
    {
        var id = await SeedRunAsync();

        Assert.True(await EndAsync(id, outcome, reason));

        var run = await LoadAsync(id);
        Assert.Equal((outcome, reason), (run.State, run.StopReason));
        Assert.NotNull(run.FinishedAt);
    }

    [Fact]
    public async Task End_aRunStoppedByHand_staysStopped()
    {
        var id = await SeedRunAsync(TidyRunState.Stopped, stopReason: "Stopped by hand");

        Assert.False(await EndAsync(id, TidyRunState.Finished));

        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Stopped, "Stopped by hand"), (run.State, run.StopReason));
    }

    [Fact]
    public async Task End_asRunning_isRefused_andUnknownIsNotFound()
    {
        var id = await SeedRunAsync();

        await Assert.ThrowsAsync<DomainRuleException>(() => EndAsync(id, TidyRunState.Running));
        await Assert.ThrowsAsync<NotFoundException>(() => EndAsync(404, TidyRunState.Finished));
    }

    // ─── FailInterruptedTidyRuns ──────────────────────────────────────

    [Fact]
    public async Task FailInterrupted_failsRunningRunsStartedBefore_only()
    {
        var old = await SeedRunAsync(startedAt: Started.AddHours(-1));
        var current = await SeedRunAsync(startedAt: Started.AddMinutes(1));
        var finished = await SeedRunAsync(TidyRunState.Finished, startedAt: Started.AddHours(-2));

        var failed = await new FailInterruptedTidyRunsHandler(_factory).HandleAsync(new FailInterruptedTidyRuns(Started));

        Assert.Equal(1, failed);
        var oldRun = await LoadAsync(old);
        Assert.Equal((TidyRunState.Failed, "Interrupted by an app restart"), (oldRun.State, oldRun.StopReason));
        Assert.Equal(TidyRunState.Running, (await LoadAsync(current)).State);
        Assert.Equal(TidyRunState.Finished, (await LoadAsync(finished)).State);
    }

    // ─── GetRunningTidyRun ────────────────────────────────────────────

    [Fact]
    public async Task GetRunning_returnsTheRunningRun_orNull()
    {
        var handler = new GetRunningTidyRunHandler(_factory);
        await SeedRunAsync(TidyRunState.Finished);
        Assert.Null(await handler.HandleAsync(new GetRunningTidyRun(Prices)));

        var id = await SeedRunAsync();

        var running = await handler.HandleAsync(new GetRunningTidyRun(Prices));
        Assert.Equal((id, TidyRunState.Running, 50), (running!.Id, running.State, running.BookLimit));
    }

    [Fact]
    public async Task GetRunning_carriesTheRunsTokens_andUnpricedModels()
    {
        var id = await SeedRunAsync();
        await SeedUsageAsync(id, "claude-sonnet-4-6", 1000, 100);
        await SeedUsageAsync(id, "mystery-model", 500, 50);
        await SeedUsageAsync(null, "other-model", 7, 7);

        var running = await new GetRunningTidyRunHandler(_factory).HandleAsync(new GetRunningTidyRun(Prices));

        Assert.Equal((1500L, 150L), (running!.InputTokens, running.OutputTokens));
        Assert.Equal(["mystery-model"], running.UnpricedModels);
    }

    // ─── GetTidyRunSpend ──────────────────────────────────────────────

    [Fact]
    public async Task Spend_sumsOnlyTheRunsOwnRows_pricedPerModel()
    {
        var id = await SeedRunAsync();
        var other = await SeedRunAsync(TidyRunState.Finished);
        await SeedUsageAsync(id, "claude-sonnet-4-6", 1_000_000, 100_000);   // 3.00 + 1.50
        await SeedUsageAsync(id, "CLAUDE-SONNET-4-6", 1_000_000, 0);         // 3.00, same price case-insensitively
        await SeedUsageAsync(id, "gpt-4o", 200_000, 0);                      // 0.50
        await SeedUsageAsync(other, "claude-sonnet-4-6", 1_000_000, 0);
        await SeedUsageAsync(null, "claude-sonnet-4-6", 1_000_000, 0);

        var spend = await new GetTidyRunSpendHandler(_factory).HandleAsync(new GetTidyRunSpend(id, Prices));

        Assert.Equal(8.00m, spend.SpentUsd);
        Assert.Empty(spend.UnpricedModels);
    }

    [Fact]
    public async Task Spend_namesAModelWithNoPrice()
    {
        var id = await SeedRunAsync();
        await SeedUsageAsync(id, "claude-sonnet-4-6", 1_000_000, 0);
        await SeedUsageAsync(id, "mystery-model", 500, 50);

        var spend = await new GetTidyRunSpendHandler(_factory).HandleAsync(new GetTidyRunSpend(id, Prices));

        Assert.Equal(3.00m, spend.SpentUsd);
        Assert.Equal(["mystery-model"], spend.UnpricedModels);
    }

    [Fact]
    public async Task Spend_ofARunWithNoCalls_isZero()
    {
        var id = await SeedRunAsync();

        var spend = await new GetTidyRunSpendHandler(_factory).HandleAsync(new GetTidyRunSpend(id, Prices));

        Assert.Equal(0m, spend.SpentUsd);
        Assert.Empty(spend.UnpricedModels);
    }
}
