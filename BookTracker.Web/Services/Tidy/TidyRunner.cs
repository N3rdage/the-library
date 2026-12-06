using BookTracker.Application;
using BookTracker.Application.Ai;
using BookTracker.Application.Tidy;
using BookTracker.Data.Models;
using Microsoft.Extensions.Options;

namespace BookTracker.Web.Services.Tidy;

// Hosted service that carries out tidy-up runs, one at a time. On start it
// fails every run left running by an earlier process (FailInterruptedTidyRuns
// with this process's start time, so a run started here is never swept); then
// every PollInterval it picks up the running run, if any, and works through it
// with the ITidyStrategy for its kind. Everything goes through IDispatcher.
//
// Before each book the run is re-read, so a run stopped by hand makes no more
// calls, and the book limit and any dollar limit are checked. The spend is
// counted from the run's own AiUsage rows (each examine runs inside
// AiUsageScope.BeginTidyRun) and priced from AI:Prices; with at most one call
// per examine, a run overspends by at most one call. A run with a dollar limit
// is refused at the start when a default model has no price (TidyRunPricing),
// and a model with no price met during it still fails it, since its spend can
// no longer be counted; a run without a dollar limit carries on to its book
// limit, recording the spend of its priced models. A strategy that
// throws fails the run with the exception's message; shutdown is not a
// failure, and the run it interrupts is failed by the next start's sweep.
public sealed class TidyRunner(
    IServiceScopeFactory scopeFactory,
    IOptions<AIOptions> aiOptions,
    ILogger<TidyRunner> logger) : BackgroundService
{
    public const string BookLimitReached = "Book limit reached";
    public const string DollarLimitReached = "Dollar limit reached";

    /// <summary>How soon a run started on /tidy is picked up.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    // Taken when the host builds the service, before any request can start a
    // run, so the sweep below never fails a run of this process.
    private readonly DateTime _processStartedAt = DateTime.UtcNow;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var swept = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
                if (!swept)
                {
                    var failed = await dispatcher.Send(new FailInterruptedTidyRuns(_processStartedAt), stoppingToken);
                    if (failed > 0) logger.LogWarning("Failed {Count} tidy-up runs interrupted by a restart.", failed);
                    swept = true;
                }

                var strategies = scope.ServiceProvider.GetServices<ITidyStrategy>();
                await RunOnceAsync(dispatcher, strategies, aiOptions.Value.Prices, logger, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Tidy-up runner tick failed; will retry next interval.");
            }

            try { await Task.Delay(PollInterval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Works through the running run, if there is one, until it ends
    /// or is stopped, and returns whether there was one. A failure ends the run
    /// as failed and is logged; cancellation of <paramref name="ct"/>
    /// propagates and leaves the run running.</summary>
    internal static async Task<bool> RunOnceAsync(
        IDispatcher dispatcher,
        IEnumerable<ITidyStrategy> strategies,
        IReadOnlyDictionary<string, AiModelPrice> prices,
        ILogger logger,
        CancellationToken ct)
    {
        var run = await dispatcher.Query(new GetRunningTidyRun(prices), ct);
        if (run is null) return false;

        try
        {
            await ProcessAsync(dispatcher, strategies, prices, run, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Tidy-up run {RunId} ({Kind}) failed", run.Id, run.Kind);
            var reason = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            await dispatcher.Send(new EndTidyRun(run.Id, TidyRunState.Failed, reason), ct);
        }
        return true;
    }

    private static async Task ProcessAsync(
        IDispatcher dispatcher,
        IEnumerable<ITidyStrategy> strategies,
        IReadOnlyDictionary<string, AiModelPrice> prices,
        TidyRunRow run,
        CancellationToken ct)
    {
        var strategy = strategies.FirstOrDefault(s => s.Kind == run.Kind);
        if (strategy is null)
        {
            await dispatcher.Send(new EndTidyRun(run.Id, TidyRunState.Failed, $"There is no tidy-up strategy for {run.Kind} yet."), ct);
            return;
        }

        var spend = await dispatcher.Query(new GetTidyRunSpend(run.Id, prices), ct);
        if (await FailedUnpricedAsync(dispatcher, run, spend, ct)) return;

        // A run picked up again (a tick after an EndTidyRun that itself threw)
        // has a record of every book it examined, so it skips exactly those
        // rather than paying for their calls twice. The strategy rebuilds its
        // list on every call, and the library may have changed since, so the
        // record goes by id, never by position. Each book is added as it is
        // taken, so an id the list repeats is examined once.
        var examined = run.BooksExamined;
        var done = new HashSet<int>(await dispatcher.Query(new GetTidyRunExaminedBookIds(run.Id), ct));
        foreach (var bookId in await strategy.GetBookIdsAsync(ct))
        {
            if (!done.Add(bookId)) continue;

            var current = await dispatcher.Query(new GetRunningTidyRun(prices), ct);
            if (current?.Id != run.Id) return;

            if (examined >= run.BookLimit)
            {
                await dispatcher.Send(new EndTidyRun(run.Id, TidyRunState.Stopped, BookLimitReached), ct);
                return;
            }
            if (run.DollarLimit is { } dollarLimit && spend.SpentUsd >= dollarLimit)
            {
                await dispatcher.Send(new EndTidyRun(run.Id, TidyRunState.Stopped, DollarLimitReached), ct);
                return;
            }

            IReadOnlyList<NewTidyProposal> proposals;
            using (AiUsageScope.BeginTidyRun(run.Id))
            {
                proposals = await strategy.ExamineAsync(bookId, ct);
            }
            if (proposals.Count > 0) await dispatcher.Send(new RecordTidyProposals(run.Id, proposals), ct);

            examined++;
            spend = await dispatcher.Query(new GetTidyRunSpend(run.Id, prices), ct);
            await dispatcher.Send(new RecordTidyRunProgress(run.Id, bookId, spend.SpentUsd), ct);
            if (await FailedUnpricedAsync(dispatcher, run, spend, ct)) return;
        }

        await dispatcher.Send(new EndTidyRun(run.Id, TidyRunState.Finished), ct);
    }

    // Only a run with a dollar limit needs its spend counted; one without
    // carries on to its book limit whatever its models cost.
    private static async Task<bool> FailedUnpricedAsync(IDispatcher dispatcher, TidyRunRow run, TidyRunSpend spend, CancellationToken ct)
    {
        if (run.DollarLimit is null || spend.UnpricedModels.Count == 0) return false;

        var reason = $"No price in AI:Prices for {string.Join(", ", spend.UnpricedModels)}, so the run's spend cannot be counted.";
        await dispatcher.Send(new EndTidyRun(run.Id, TidyRunState.Failed, reason), ct);
        return true;
    }
}
