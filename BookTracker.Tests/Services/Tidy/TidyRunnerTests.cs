using BookTracker.Application;
using BookTracker.Application.Ai;
using BookTracker.Application.Tidy;
using BookTracker.Data.Models;
using BookTracker.Web.Services.Tidy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookTracker.Tests.Services.Tidy;

// Integration tests for TidyRunner.RunOnceAsync against the real database and
// dispatcher, with fake strategies whose every examine records one AiUsage row
// through RecordAiUsage, as a provider does.
[Trait("Category", TestCategories.Integration)]
public class TidyRunnerTests
{
    private const string Model = "claude-sonnet-4-6";

    // 100,000 input tokens at $3 per million: $0.30 a call.
    private const int InputTokensPerCall = 100_000;
    private const decimal CostPerCall = 0.30m;

    private static readonly Dictionary<string, AiModelPrice> Prices = new(StringComparer.OrdinalIgnoreCase)
    {
        [Model] = new(3.00m, 15.00m),
    };

    private readonly TestDbContextFactory _factory = new();
    private readonly IDispatcher _dispatcher;

    public TidyRunnerTests() => _dispatcher = TestDispatcher.For(_factory);

    private sealed class FakeStrategy(
        IDispatcher dispatcher,
        int books,
        string model = Model,
        Func<int, Task>? onExamine = null) : ITidyStrategy
    {
        public List<int> Examined { get; } = [];

        /// <summary>The list the next GetBookIdsAsync returns, for a test that
        /// changes it between passes as the library would.</summary>
        public IReadOnlyList<int> BookIds { get; set; } = Enumerable.Range(1, books).ToList();

        public TidyProposalKind Kind => TidyProposalKind.BookGenres;

        public Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct) => Task.FromResult(BookIds);

        public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
        {
            Examined.Add(bookId);
            await dispatcher.Send(new RecordAiUsage("Anthropic", model, "SuggestGenres", InputTokensPerCall, 0), ct);
            if (onExamine is not null) await onExamine(bookId);
            return
            [
                new NewTidyProposal(TidyProposalKind.BookGenres, $"book:{bookId}", $"Book {bookId}", null,
                    "Space Opera", $$"""{"genreIds":[{{bookId}}]}""", "A reason.", 70),
            ];
        }
    }

    private Task<int> StartAsync(decimal? dollarLimit = 10m, int bookLimit = 50) =>
        _dispatcher.Send(new StartTidyRun(TidyProposalKind.BookGenres, dollarLimit, bookLimit));

    private Task<bool> RunOnceAsync(params ITidyStrategy[] strategies) =>
        TidyRunner.RunOnceAsync(_dispatcher, strategies, Prices, NullLogger.Instance, CancellationToken.None);

    private async Task<TidyRun> LoadAsync(int id)
    {
        await using var db = _factory.CreateDbContext();
        return await db.TidyRuns.AsNoTracking().SingleAsync(r => r.Id == id);
    }

    [Fact]
    public async Task NoRunningRun_doesNothing()
    {
        Assert.False(await RunOnceAsync(new FakeStrategy(_dispatcher, 3)));
    }

    [Fact]
    public async Task OutOfBooks_finishes_withTheProposalsAndSpendRecorded()
    {
        var id = await StartAsync();
        var strategy = new FakeStrategy(_dispatcher, 3);

        Assert.True(await RunOnceAsync(strategy));

        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Finished, 3, 3 * CostPerCall), (run.State, run.BooksExamined, run.SpentUsd));
        Assert.Null(run.StopReason);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(3, await db.TidyProposals.CountAsync(p => p.RunId == id));
        Assert.Equal(3, await db.AiUsages.CountAsync(u => u.TidyRunId == id));
    }

    [Fact]
    public async Task DollarLimit_stopsBeforeTheCallAfterTheOneThatCrossedIt()
    {
        // Calls 1-3 spend $0.90; call 4 crosses $1.00, so call 5 is never made.
        const decimal limit = 1.00m;
        var id = await StartAsync(dollarLimit: limit);
        var strategy = new FakeStrategy(_dispatcher, 10);

        await RunOnceAsync(strategy);

        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Stopped, TidyRunner.DollarLimitReached), (run.State, run.StopReason));
        Assert.Equal(4, run.BooksExamined);
        Assert.Equal([1, 2, 3, 4], strategy.Examined);
        Assert.True(run.SpentUsd >= limit);
        Assert.True(run.SpentUsd < limit + CostPerCall);
    }

    [Fact]
    public async Task BookLimit_stops_afterThatManyBooks()
    {
        var id = await StartAsync(bookLimit: 2);
        var strategy = new FakeStrategy(_dispatcher, 5);

        await RunOnceAsync(strategy);

        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Stopped, TidyRunner.BookLimitReached, 2), (run.State, run.StopReason, run.BooksExamined));
        Assert.Equal([1, 2], strategy.Examined);
    }

    [Fact]
    public async Task BookLimitEqualToTheBooks_finishes()
    {
        var id = await StartAsync(bookLimit: 3);

        await RunOnceAsync(new FakeStrategy(_dispatcher, 3));

        Assert.Equal(TidyRunState.Finished, (await LoadAsync(id)).State);
    }

    [Fact]
    public async Task StrategyThatThrows_failsTheRun_withItsMessage()
    {
        var id = await StartAsync();
        var strategy = new FakeStrategy(_dispatcher, 5, onExamine: book =>
            book == 2 ? throw new InvalidOperationException("The model answered nonsense.") : Task.CompletedTask);

        Assert.True(await RunOnceAsync(strategy));

        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Failed, "The model answered nonsense."), (run.State, run.StopReason));
        Assert.Equal(1, run.BooksExamined);
    }

    [Fact]
    public async Task StoppedByHand_makesNoMoreCalls_andStaysStopped()
    {
        var id = await StartAsync();
        var strategy = new FakeStrategy(_dispatcher, 5, onExamine: book =>
            book == 2 ? _dispatcher.Send(new StopTidyRun(id)) : Task.CompletedTask);

        await RunOnceAsync(strategy);

        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Stopped, StopTidyRun.Reason), (run.State, run.StopReason));
        Assert.Equal([1, 2], strategy.Examined);
        Assert.Equal((2, 2 * CostPerCall), (run.BooksExamined, run.SpentUsd));
    }

    [Fact]
    public async Task NoStrategyForTheKind_failsTheRun()
    {
        var id = await StartAsync();

        await RunOnceAsync();

        var run = await LoadAsync(id);
        Assert.Equal(TidyRunState.Failed, run.State);
        Assert.Equal("There is no tidy-up strategy for BookGenres yet.", run.StopReason);
    }

    [Fact]
    public async Task UnpricedModel_failsTheRun_namingTheModel_afterOneCall()
    {
        var id = await StartAsync();
        var strategy = new FakeStrategy(_dispatcher, 5, model: "mystery-model");

        await RunOnceAsync(strategy);

        var run = await LoadAsync(id);
        Assert.Equal(TidyRunState.Failed, run.State);
        Assert.Equal(
            "No price in AI:Prices for mystery-model, so the run's spend cannot be counted.", run.StopReason);
        Assert.Equal([1], strategy.Examined);
    }

    [Fact]
    public async Task UnpricedModel_withNoDollarLimit_carriesOnToTheBookLimit()
    {
        var id = await StartAsync(dollarLimit: null, bookLimit: 3);
        var strategy = new FakeStrategy(_dispatcher, 5, model: "mystery-model");

        await RunOnceAsync(strategy);

        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Stopped, TidyRunner.BookLimitReached), (run.State, run.StopReason));
        Assert.Equal([1, 2, 3], strategy.Examined);
        Assert.Equal((3, 0m), (run.BooksExamined, run.SpentUsd));
    }

    [Fact]
    public async Task NoDollarLimit_recordsTheSpendOfPricedModels_andFinishes()
    {
        var id = await StartAsync(dollarLimit: null);

        await RunOnceAsync(new FakeStrategy(_dispatcher, 4));

        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Finished, 4, 4 * CostPerCall), (run.State, run.BooksExamined, run.SpentUsd));
    }

    [Fact]
    public async Task Cancellation_propagates_andLeavesTheRunRunning()
    {
        var id = await StartAsync();
        using var cts = new CancellationTokenSource();
        var strategy = new FakeStrategy(_dispatcher, 5, onExamine: _ =>
        {
            cts.Cancel();
            return Task.FromCanceled(cts.Token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            TidyRunner.RunOnceAsync(_dispatcher, [strategy], Prices, NullLogger.Instance, cts.Token));

        Assert.Equal(TidyRunState.Running, (await LoadAsync(id)).State);
    }

    // Fails the first EndTidyRun(Failed), as a database blip would, and passes
    // everything else through.
    private sealed class EndFailsOnceDispatcher(IDispatcher inner) : IDispatcher
    {
        private bool _thrown;

        public Task Send(ICommand command, CancellationToken ct = default) => inner.Send(command, ct);

        public Task<TResult> Send<TResult>(ICommand<TResult> command, CancellationToken ct = default)
        {
            if (!_thrown && command is EndTidyRun { Outcome: TidyRunState.Failed })
            {
                _thrown = true;
                throw new InvalidOperationException("The database dropped the connection.");
            }
            return inner.Send(command, ct);
        }

        public Task<TResult> Query<TResult>(IQuery<TResult> query, CancellationToken ct = default) => inner.Query(query, ct);
    }

    [Fact]
    public async Task ResumedRun_afterEndingItFailed_doesNotRedoTheBooksAlreadyExamined()
    {
        var id = await StartAsync();
        var thrown = false;
        var strategy = new FakeStrategy(_dispatcher, 5, onExamine: book =>
        {
            if (book != 3 || thrown) return Task.CompletedTask;
            thrown = true;
            throw new InvalidOperationException("The model answered nonsense.");
        });
        var dispatcher = new EndFailsOnceDispatcher(_dispatcher);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TidyRunner.RunOnceAsync(dispatcher, [strategy], Prices, NullLogger.Instance, CancellationToken.None));
        var interrupted = await LoadAsync(id);
        Assert.Equal((TidyRunState.Running, 2), (interrupted.State, interrupted.BooksExamined));

        await TidyRunner.RunOnceAsync(dispatcher, [strategy], Prices, NullLogger.Instance, CancellationToken.None);

        // Books 1 and 2 are examined once; the one that threw is tried again.
        Assert.Equal([1, 2, 3, 3, 4, 5], strategy.Examined);
        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Finished, 5), (run.State, run.BooksExamined));
    }

    [Theory]
    // Book 1, ahead of the books not yet examined, was deleted.
    [InlineData(new[] { 2, 3, 4, 5 }, new[] { 3, 4, 5 })]
    // The list came back in another order.
    [InlineData(new[] { 5, 4, 3, 2, 1 }, new[] { 5, 4, 3 })]
    public async Task ResumedRun_afterTheListChanged_examinesEveryBookNotYetExamined_once(
        int[] listOnResume, int[] examinedOnResume)
    {
        var id = await StartAsync();
        var thrown = false;
        var strategy = new FakeStrategy(_dispatcher, 5, onExamine: book =>
        {
            if (book != 3 || thrown) return Task.CompletedTask;
            thrown = true;
            throw new InvalidOperationException("The model answered nonsense.");
        });
        var dispatcher = new EndFailsOnceDispatcher(_dispatcher);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TidyRunner.RunOnceAsync(dispatcher, [strategy], Prices, NullLogger.Instance, CancellationToken.None));
        Assert.Equal([1, 2, 3], strategy.Examined);

        strategy.BookIds = listOnResume;
        strategy.Examined.Clear();
        await TidyRunner.RunOnceAsync(dispatcher, [strategy], Prices, NullLogger.Instance, CancellationToken.None);

        Assert.Equal(examinedOnResume, strategy.Examined);
        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Finished, 5), (run.State, run.BooksExamined));
        await using var db = _factory.CreateDbContext();
        var recorded = await db.TidyRunExaminedBooks.Where(e => e.TidyRunId == id).Select(e => e.BookId).OrderBy(b => b).ToListAsync();
        Assert.Equal([1, 2, 3, 4, 5], recorded);
    }

    [Fact]
    public async Task ResumedRun_skipsExactlyTheRecordedBooks()
    {
        var id = await StartAsync();
        await _dispatcher.Send(new RecordTidyRunProgress(id, 2, 0m));
        await _dispatcher.Send(new RecordTidyRunProgress(id, 4, 0m));
        var strategy = new FakeStrategy(_dispatcher, 5);

        await RunOnceAsync(strategy);

        Assert.Equal([1, 3, 5], strategy.Examined);
        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Finished, 5), (run.State, run.BooksExamined));
    }

    [Fact]
    public async Task ResumedRun_countsTheRecordedBooks_towardsTheBookLimit()
    {
        var id = await StartAsync(bookLimit: 3);
        await _dispatcher.Send(new RecordTidyRunProgress(id, 2, 0m));
        await _dispatcher.Send(new RecordTidyRunProgress(id, 4, 0m));
        var strategy = new FakeStrategy(_dispatcher, 5);

        await RunOnceAsync(strategy);

        Assert.Equal([1], strategy.Examined);
        var run = await LoadAsync(id);
        Assert.Equal((TidyRunState.Stopped, TidyRunner.BookLimitReached, 3), (run.State, run.StopReason, run.BooksExamined));
    }
}
