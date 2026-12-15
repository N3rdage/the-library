using BookTracker.Application;
using BookTracker.Application.Ai;
using BookTracker.Application.Tidy;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookTracker.Tests.Application.Tidy;

// Integration tests for the tidy-up proposal store: RecordTidyProposals'
// skip rules, the accept and reject decisions, and the two read queries.
// Appliers are fakes handed to the handlers; the entity rules are covered by
// TidyProposalTests.
[Trait("Category", TestCategories.Integration)]
public class TidyProposalHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private static readonly DateTime Started = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);

    private static readonly Dictionary<string, AiModelPrice> NoPrices = [];

    private sealed class FakeApplier(TidyProposalKind kind, Exception? failure = null) : ITidyProposalApplier
    {
        public List<TidyProposalToApply> Applied { get; } = [];

        public TidyProposalKind Kind => kind;

        public Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct)
        {
            Applied.Add(proposal);
            return failure is null ? Task.CompletedTask : Task.FromException(failure);
        }
    }

    private sealed class ListLogger : ILogger<AcceptTidyProposalHandler>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }

    private async Task<int> SeedRunAsync(
        TidyProposalKind kind = TidyProposalKind.BookGenres, DateTime? startedAt = null, decimal? dollarLimit = 2.00m)
    {
        await using var db = _factory.CreateDbContext();
        var run = new TidyRun(kind, startedAt ?? Started, dollarLimit, bookLimit: 50);
        db.TidyRuns.Add(run);
        await db.SaveChangesAsync();
        return run.Id;
    }

    private async Task<int> SeedProposalAsync(
        int runId,
        TidyProposalKind kind = TidyProposalKind.BookGenres,
        string subjectKey = "book:12",
        string payload = """{"genreIds":[4]}""",
        string subjectLabel = "Foundation",
        TidyProposalState state = TidyProposalState.Waiting)
    {
        await using var db = _factory.CreateDbContext();
        var proposal = TidyProposal.Create(
            runId, kind, subjectKey, subjectLabel, "Science Fiction", "Space Opera", payload,
            "A reason.", 70, Started);
        if (state == TidyProposalState.Accepted) proposal.Accept(Started.AddHours(1));
        if (state == TidyProposalState.Rejected) proposal.Reject(Started.AddHours(1));
        db.TidyProposals.Add(proposal);
        await db.SaveChangesAsync();
        return proposal.Id;
    }

    private static NewTidyProposal New(
        string subjectKey = "book:12",
        string payload = """{"genreIds":[4]}""",
        TidyProposalKind kind = TidyProposalKind.BookGenres) =>
        new(kind, subjectKey, "Foundation", "Science Fiction", "Space Opera", payload, "A reason.", 70);

    private Task<int> RecordAsync(int runId, params NewTidyProposal[] proposals) =>
        new RecordTidyProposalsHandler(_factory).HandleAsync(new RecordTidyProposals(runId, proposals));

    private Task<TidyDecisionResult> AcceptAsync(int id, params ITidyProposalApplier[] appliers) =>
        new AcceptTidyProposalHandler(_factory, appliers, NullLogger<AcceptTidyProposalHandler>.Instance).HandleAsync(new AcceptTidyProposal(id));

    private Task<TidyDecisionResult> RejectAsync(int id) =>
        new RejectTidyProposalHandler(_factory).HandleAsync(new RejectTidyProposal(id));

    private async Task<TidyProposal> LoadAsync(int id)
    {
        await using var db = _factory.CreateDbContext();
        return await db.TidyProposals.AsNoTracking().SingleAsync(p => p.Id == id);
    }

    // ─── RecordTidyProposals ──────────────────────────────────────────

    [Fact]
    public async Task Record_storesWaitingProposals_andReturnsTheCount()
    {
        var runId = await SeedRunAsync();

        var recorded = await RecordAsync(runId, New("book:1"), New("book:2"));

        Assert.Equal(2, recorded);
        await using var db = _factory.CreateDbContext();
        var rows = await db.TidyProposals.OrderBy(p => p.SubjectKey).ToListAsync();
        Assert.Equal(["book:1", "book:2"], rows.Select(r => r.SubjectKey));
        Assert.All(rows, r =>
        {
            Assert.Equal(runId, r.RunId);
            Assert.Equal(TidyProposalState.Waiting, r.State);
            Assert.Equal(DateTimeKind.Utc, r.CreatedAt.Kind);
            Assert.Equal(TidyProposal.ComputeFingerprint(r.Kind, r.SubjectKey, r.Payload), r.Fingerprint);
        });
    }

    [Fact]
    public async Task Record_skipsAFingerprintAlreadyOnRecord_inAnyState()
    {
        var runId = await SeedRunAsync();
        await SeedProposalAsync(runId, subjectKey: "book:1", state: TidyProposalState.Rejected);
        await SeedProposalAsync(runId, subjectKey: "book:2", state: TidyProposalState.Accepted);

        var recorded = await RecordAsync(runId, New("book:1"), New("book:2"), New("book:3"));

        Assert.Equal(1, recorded);
        await using var db = _factory.CreateDbContext();
        var waiting = await db.TidyProposals.Where(p => p.State == TidyProposalState.Waiting).SingleAsync();
        Assert.Equal("book:3", waiting.SubjectKey);
    }

    [Fact]
    public async Task Record_sameFingerprintUnderAnotherKind_isRecorded()
    {
        var runId = await SeedRunAsync();
        await SeedProposalAsync(runId, kind: TidyProposalKind.BookGenres, state: TidyProposalState.Rejected);

        var recorded = await RecordAsync(runId, New(kind: TidyProposalKind.Cover));

        Assert.Equal(1, recorded);
    }

    [Fact]
    public async Task Record_skipsASubjectWithAWaitingProposal_evenWithANewPayload()
    {
        var runId = await SeedRunAsync();
        await SeedProposalAsync(runId, subjectKey: "book:1", payload: """{"genreIds":[4]}""");

        var recorded = await RecordAsync(runId, New("book:1", """{"genreIds":[9]}"""));

        Assert.Equal(0, recorded);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(1, await db.TidyProposals.CountAsync());
    }

    [Fact]
    public async Task Record_subjectWhoseProposalWasDecided_takesANewPayload()
    {
        var runId = await SeedRunAsync();
        await SeedProposalAsync(runId, subjectKey: "book:1", payload: """{"genreIds":[4]}""", state: TidyProposalState.Rejected);

        var recorded = await RecordAsync(runId, New("book:1", """{"genreIds":[9]}"""));

        Assert.Equal(1, recorded);
    }

    [Fact]
    public async Task Record_dedupesWithinTheBatch_firstForASubjectWins()
    {
        var runId = await SeedRunAsync();

        var recorded = await RecordAsync(runId,
            New("book:1", """{"genreIds":[4]}"""),
            New("book:1", """{"genreIds":[4]}"""),
            New("book:1", """{"genreIds":[9]}"""),
            New("book:2"));

        Assert.Equal(2, recorded);
        await using var db = _factory.CreateDbContext();
        var book1 = await db.TidyProposals.SingleAsync(p => p.SubjectKey == "book:1");
        Assert.Equal("""{"genreIds":[4]}""", book1.Payload);
    }

    [Fact]
    public async Task Record_emptyBatch_recordsNothing()
    {
        var runId = await SeedRunAsync();

        Assert.Equal(0, await RecordAsync(runId));
    }

    [Fact]
    public async Task Record_unknownRun_throwsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => RecordAsync(404, New()));
    }

    [Fact]
    public async Task Record_aProposalBreakingARule_recordsNothing()
    {
        var runId = await SeedRunAsync();
        var bad = New("book:2") with { Confidence = 101 };

        await Assert.ThrowsAsync<DomainRuleException>(() => RecordAsync(runId, New("book:1"), bad));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.TidyProposals.CountAsync());
    }

    // ─── AcceptTidyProposal ───────────────────────────────────────────

    [Fact]
    public async Task Accept_callsTheApplierForTheKind_thenMarksAccepted()
    {
        var runId = await SeedRunAsync();
        var id = await SeedProposalAsync(runId, subjectKey: "book:12", payload: """{"genreIds":[4]}""");
        var applier = new FakeApplier(TidyProposalKind.BookGenres);
        var other = new FakeApplier(TidyProposalKind.Cover);
        var before = DateTime.UtcNow;

        var result = await AcceptAsync(id, other, applier);

        Assert.Equal(TidyDecisionResult.Success(id), result);
        var applied = Assert.Single(applier.Applied);
        Assert.Equal(new TidyProposalToApply(id, TidyProposalKind.BookGenres, "book:12", """{"genreIds":[4]}"""), applied);
        Assert.Empty(other.Applied);

        var row = await LoadAsync(id);
        Assert.Equal(TidyProposalState.Accepted, row.State);
        Assert.NotNull(row.DecidedAt);
        Assert.Equal(DateTimeKind.Utc, row.DecidedAt!.Value.Kind);
        Assert.InRange(row.DecidedAt.Value, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task Accept_applierThrows_failsWithAPlainMessage_andStaysWaiting()
    {
        var runId = await SeedRunAsync();
        var id = await SeedProposalAsync(runId);
        var applier = new FakeApplier(TidyProposalKind.BookGenres, new InvalidOperationException("Cannot insert duplicate key in object dbo.Books."));

        var result = await AcceptAsync(id, applier);

        Assert.Equal(TidyDecisionResult.Failure(id, TidyDecisionResult.ApplyFailed), result);
        Assert.Single(applier.Applied);
        var row = await LoadAsync(id);
        Assert.Equal(TidyProposalState.Waiting, row.State);
        Assert.Null(row.DecidedAt);
    }

    [Fact]
    public async Task Accept_applierThrows_logsTheErrorWithTheException()
    {
        var runId = await SeedRunAsync();
        var id = await SeedProposalAsync(runId);
        var failure = new InvalidOperationException("Cannot insert duplicate key in object dbo.Books.");
        var logger = new ListLogger();

        await new AcceptTidyProposalHandler(_factory, [new FakeApplier(TidyProposalKind.BookGenres, failure)], logger)
            .HandleAsync(new AcceptTidyProposal(id));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(failure, entry.Exception);
        Assert.Contains($"proposal {id}", entry.Message);
    }

    [Fact]
    public async Task Accept_applierRefusesWithADomainRule_failsWithItsMessage_andStaysWaiting()
    {
        var runId = await SeedRunAsync();
        var id = await SeedProposalAsync(runId);
        var applier = new FakeApplier(TidyProposalKind.BookGenres, new DomainRuleException("Genre 4 no longer exists."));

        var result = await AcceptAsync(id, applier);

        Assert.Equal(TidyDecisionResult.Failure(id, "Genre 4 no longer exists."), result);
        var row = await LoadAsync(id);
        Assert.Equal(TidyProposalState.Waiting, row.State);
    }

    [Fact]
    public async Task Accept_applierCancelled_propagates_andStaysWaiting()
    {
        var runId = await SeedRunAsync();
        var id = await SeedProposalAsync(runId);
        var applier = new FakeApplier(TidyProposalKind.BookGenres, new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(() => AcceptAsync(id, applier));

        Assert.Equal(TidyProposalState.Waiting, (await LoadAsync(id)).State);
    }

    [Fact]
    public async Task Accept_noApplierForTheKind_failsCleanly_andStaysWaiting()
    {
        var runId = await SeedRunAsync();
        var id = await SeedProposalAsync(runId, kind: TidyProposalKind.GenreMerge);
        var unrelated = new FakeApplier(TidyProposalKind.BookGenres);

        var result = await AcceptAsync(id, unrelated);

        Assert.False(result.Succeeded);
        Assert.Equal("There is no applier for GenreMerge proposals yet.", result.Error);
        Assert.Empty(unrelated.Applied);
        Assert.Equal(TidyProposalState.Waiting, (await LoadAsync(id)).State);
    }

    [Fact]
    public async Task Accept_throughTheDispatcher_reachesTheKindsConventionRegisteredApplier()
    {
        var runId = await SeedRunAsync();
        var id = await SeedProposalAsync(runId, kind: TidyProposalKind.GenreMerge);

        var result = await TestDispatcher.For(_factory).Send(new AcceptTidyProposal(id));

        Assert.False(result.Succeeded);
        Assert.Equal("This proposal does not name a genre.", result.Error);
        Assert.Equal(TidyProposalState.Waiting, (await LoadAsync(id)).State);
    }

    [Theory]
    [InlineData(TidyProposalState.Accepted, "This proposal has already been accepted.")]
    [InlineData(TidyProposalState.Rejected, "This proposal has already been rejected.")]
    public async Task Accept_alreadyDecided_fails_withoutCallingTheApplier(TidyProposalState state, string error)
    {
        var runId = await SeedRunAsync();
        var id = await SeedProposalAsync(runId, state: state);
        var applier = new FakeApplier(TidyProposalKind.BookGenres);

        var result = await AcceptAsync(id, applier);

        Assert.Equal(TidyDecisionResult.Failure(id, error), result);
        Assert.Empty(applier.Applied);
        Assert.Equal(state, (await LoadAsync(id)).State);
    }

    [Fact]
    public async Task Accept_unknownId_throwsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => AcceptAsync(404, new FakeApplier(TidyProposalKind.BookGenres)));
    }

    // ─── AcceptTidyProposals ──────────────────────────────────────────

    [Fact]
    public async Task AcceptMany_returnsOneResultPerIdInOrder_andAFailureDoesNotStopTheRest()
    {
        var runId = await SeedRunAsync();
        var first = await SeedProposalAsync(runId, subjectKey: "book:1");
        var decided = await SeedProposalAsync(runId, subjectKey: "book:2", state: TidyProposalState.Rejected);
        var noApplier = await SeedProposalAsync(runId, kind: TidyProposalKind.GenreMerge, subjectKey: "book:3");
        var last = await SeedProposalAsync(runId, subjectKey: "book:4");
        var applier = new FakeApplier(TidyProposalKind.BookGenres);

        var results = await new AcceptTidyProposalsHandler(_factory, [applier], NullLogger<AcceptTidyProposalsHandler>.Instance)
            .HandleAsync(new AcceptTidyProposals([first, 404, decided, noApplier, last]));

        Assert.Equal([first, 404, decided, noApplier, last], results.Select(r => r.Id));
        Assert.Equal([true, false, false, false, true], results.Select(r => r.Succeeded));
        Assert.Equal("Tidy-up proposal 404 not found.", results[1].Error);
        Assert.Equal("This proposal has already been rejected.", results[2].Error);
        Assert.Equal("There is no applier for GenreMerge proposals yet.", results[3].Error);
        Assert.Equal([first, last], applier.Applied.Select(a => a.Id));

        Assert.Equal(TidyProposalState.Accepted, (await LoadAsync(first)).State);
        Assert.Equal(TidyProposalState.Waiting, (await LoadAsync(noApplier)).State);
        Assert.Equal(TidyProposalState.Accepted, (await LoadAsync(last)).State);
    }

    // ─── RejectTidyProposals ──────────────────────────────────────────

    [Fact]
    public async Task RejectMany_returnsOneResultPerIdInOrder_andAFailureDoesNotStopTheRest()
    {
        var runId = await SeedRunAsync();
        var first = await SeedProposalAsync(runId, subjectKey: "book:1");
        var decided = await SeedProposalAsync(runId, subjectKey: "book:2", state: TidyProposalState.Accepted);
        var last = await SeedProposalAsync(runId, subjectKey: "book:3");

        var results = await new RejectTidyProposalsHandler(_factory)
            .HandleAsync(new RejectTidyProposals([first, 404, decided, last]));

        Assert.Equal([first, 404, decided, last], results.Select(r => r.Id));
        Assert.Equal([true, false, false, true], results.Select(r => r.Succeeded));
        Assert.Equal("Tidy-up proposal 404 not found.", results[1].Error);
        Assert.Equal("This proposal has already been accepted.", results[2].Error);

        var rejected = await LoadAsync(first);
        Assert.Equal(TidyProposalState.Rejected, rejected.State);
        Assert.NotNull(rejected.DecidedAt);
        Assert.Equal(TidyProposalState.Accepted, (await LoadAsync(decided)).State);
        Assert.Equal(TidyProposalState.Rejected, (await LoadAsync(last)).State);
    }

    // ─── RejectTidyProposal ───────────────────────────────────────────

    [Fact]
    public async Task Reject_waiting_marksRejectedWithDecidedAt()
    {
        var runId = await SeedRunAsync();
        var id = await SeedProposalAsync(runId);

        var result = await RejectAsync(id);

        Assert.Equal(TidyDecisionResult.Success(id), result);
        var row = await LoadAsync(id);
        Assert.Equal(TidyProposalState.Rejected, row.State);
        Assert.NotNull(row.DecidedAt);
    }

    [Fact]
    public async Task Reject_alreadyDecided_fails_andLeavesTheDecision()
    {
        var runId = await SeedRunAsync();
        var id = await SeedProposalAsync(runId, state: TidyProposalState.Accepted);

        var result = await RejectAsync(id);

        Assert.Equal(TidyDecisionResult.Failure(id, "This proposal has already been accepted."), result);
        Assert.Equal(TidyProposalState.Accepted, (await LoadAsync(id)).State);
    }

    [Fact]
    public async Task Reject_unknownId_throwsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => RejectAsync(404));
    }

    [Fact]
    public async Task Rejected_isNotRecordedAgain()
    {
        var runId = await SeedRunAsync();
        await RecordAsync(runId, New("book:1"));
        await using (var db = _factory.CreateDbContext())
        {
            var id = await db.TidyProposals.Select(p => p.Id).SingleAsync();
            await RejectAsync(id);
        }

        Assert.Equal(0, await RecordAsync(runId, New("book:1")));
    }

    // ─── GetTidyProposals ─────────────────────────────────────────────

    [Fact]
    public async Task GetProposals_filtersByKindAndState_orderedByKindThenSubjectLabel()
    {
        var runId = await SeedRunAsync();
        var zebra = await SeedProposalAsync(runId, subjectKey: "book:1", subjectLabel: "Zebra");
        var alpha = await SeedProposalAsync(runId, subjectKey: "book:2", subjectLabel: "Alpha");
        var rejected = await SeedProposalAsync(runId, subjectKey: "book:3", subjectLabel: "Middle", state: TidyProposalState.Rejected);
        var genre = await SeedProposalAsync(runId, kind: TidyProposalKind.GenreRename, subjectKey: "genre:4", subjectLabel: "Aardvark");
        var handler = new GetTidyProposalsHandler(_factory);

        var all = await handler.HandleAsync(new GetTidyProposals(null, null));
        var waitingGenres = await handler.HandleAsync(new GetTidyProposals(TidyProposalKind.BookGenres, TidyProposalState.Waiting));
        var rejectedAnyKind = await handler.HandleAsync(new GetTidyProposals(null, TidyProposalState.Rejected));
        var renames = await handler.HandleAsync(new GetTidyProposals(TidyProposalKind.GenreRename, null));

        Assert.Equal([alpha, rejected, zebra, genre], all.Select(r => r.Id));
        Assert.Equal([alpha, zebra], waitingGenres.Select(r => r.Id));
        Assert.Equal([rejected], rejectedAnyKind.Select(r => r.Id));
        Assert.Equal([genre], renames.Select(r => r.Id));
    }

    [Fact]
    public async Task GetProposals_projectsTheDisplayFields()
    {
        var runId = await SeedRunAsync();
        var id = await SeedProposalAsync(runId, subjectKey: "book:12", subjectLabel: "Foundation", state: TidyProposalState.Accepted);

        var row = Assert.Single(await new GetTidyProposalsHandler(_factory).HandleAsync(new GetTidyProposals(null, null)));

        Assert.Equal(
            new TidyProposalRow(id, runId, TidyProposalKind.BookGenres, "book:12", "Foundation", "Science Fiction",
                "Space Opera", "A reason.", 70, TidyProposalState.Accepted, Started, Started.AddHours(1)),
            row);
        Assert.Equal(DateTimeKind.Utc, row.CreatedAt.Kind);
    }

    // ─── GetTidyRuns ──────────────────────────────────────────────────

    [Fact]
    public async Task GetRuns_newestStartFirst_withEveryField()
    {
        var older = await SeedRunAsync(startedAt: Started.AddDays(-1));
        var newest = await SeedRunAsync(TidyProposalKind.Cover, Started.AddDays(1));
        int finished;
        await using (var db = _factory.CreateDbContext())
        {
            var run = new TidyRun(
                TidyProposalKind.GenreMerge, Started, 5.00m, 200, TidyRunState.Stopped,
                Started.AddMinutes(12), booksExamined: 37, spentUsd: 0.004215m, stopReason: "Dollar limit reached.");
            db.TidyRuns.Add(run);
            await db.SaveChangesAsync();
            finished = run.Id;
        }

        var runs = await new GetTidyRunsHandler(_factory).HandleAsync(new GetTidyRuns(NoPrices));

        Assert.Equal([newest, finished, older], runs.Select(r => r.Id));
        Assert.Empty(runs[1].UnpricedModels);
        Assert.Equal(
            new TidyRunRow(finished, TidyProposalKind.GenreMerge, Started, Started.AddMinutes(12), 5.00m, 200,
                37, 0.004215m, TidyRunState.Stopped, "Dollar limit reached.", 0, 0, runs[1].UnpricedModels),
            runs[1]);
        Assert.Equal(DateTimeKind.Utc, runs[1].StartedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, runs[1].FinishedAt!.Value.Kind);
        Assert.Equal(TidyRunState.Running, runs[0].State);
        Assert.Null(runs[0].FinishedAt);
    }

    [Fact]
    public async Task GetRuns_withNoRuns_isEmpty()
    {
        Assert.Empty(await new GetTidyRunsHandler(_factory).HandleAsync(new GetTidyRuns(NoPrices)));
    }

    [Fact]
    public async Task GetRuns_sumEachRunsOwnTokens_andNameItsUnpricedModels()
    {
        var limited = await SeedRunAsync();
        var unlimited = await SeedRunAsync(TidyProposalKind.Cover, Started.AddDays(1), dollarLimit: null);
        await using (var db = _factory.CreateDbContext())
        {
            db.AiUsages.AddRange(
                Usage(limited, "claude-sonnet-4-6", 1000, 100),
                Usage(limited, "claude-sonnet-4-6", 500, 50),
                Usage(unlimited, "mystery-model", 300, 30),
                Usage(unlimited, "claude-sonnet-4-6", 200, 20),
                Usage(null, "mystery-model", 9999, 9999));
            await db.SaveChangesAsync();
        }
        var prices = new Dictionary<string, AiModelPrice> { ["Claude-Sonnet-4-6"] = new(3.00m, 15.00m) };

        var runs = await new GetTidyRunsHandler(_factory).HandleAsync(new GetTidyRuns(prices));

        var byId = runs.ToDictionary(r => r.Id);
        Assert.Equal((1500L, 150L), (byId[limited].InputTokens, byId[limited].OutputTokens));
        Assert.Empty(byId[limited].UnpricedModels);
        Assert.Equal((500L, 50L), (byId[unlimited].InputTokens, byId[unlimited].OutputTokens));
        Assert.Equal(["mystery-model"], byId[unlimited].UnpricedModels);
        Assert.Null(byId[unlimited].DollarLimit);
    }

    private static AiUsage Usage(int? runId, string model, int input, int output) => new()
    {
        OccurredAt = Started, Provider = "Anthropic", Model = model, Operation = "SuggestGenres",
        InputTokens = input, OutputTokens = output, TidyRunId = runId,
    };
}
