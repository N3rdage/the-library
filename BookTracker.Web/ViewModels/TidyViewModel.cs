using System.Globalization;
using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Data.Models;
using BookTracker.Web.Services.Tidy;

namespace BookTracker.Web.ViewModels;

// View model for /tidy: the AI tidy-up proposals of one kind and state (all
// kinds and waiting by default), each accepted or rejected on its own row, or
// every waiting one shown at once. A decision that cannot be made (it was
// decided elsewhere, or the change failed) leaves its message on that row in
// RowErrors and the row where it is; any other decision reloads the list.
//
// Above the proposals, the tidy-up runs: a run of a kind that has a strategy is
// started under a book limit and an optional dollar limit, a running one can
// be stopped, and the history shows each run's state, progress, spend and
// tokens. A start with a dollar limit is refused when a default model has no
// price (TidyRunPricing). The page refreshes the runs while one is running and
// reloads the proposals when it ends.
public class TidyViewModel(
    IDispatcher dispatcher,
    IEnumerable<TidyStrategyRegistration> strategies,
    TidyRunPricing pricing) : DispatchingViewModel
{
    /// <summary>The kinds a run can be started for: those with a
    /// strategy.</summary>
    public IReadOnlyList<TidyProposalKind> AvailableKinds { get; } =
        strategies.Select(s => s.Kind).Distinct().Order().ToList();

    public List<TidyRunRow> Runs { get; private set; } = [];
    public TidyProposalKind? StartKind { get; private set; }
    /// <summary>Null starts a run with no dollar limit.</summary>
    public decimal? StartDollarLimit { get; set; } = TidyRunDefaults.FirstDollarLimit;
    public int StartBookLimit { get; set; } = TidyRunDefaults.PilotBookLimit;

    /// <summary>Why the last start or stop was refused.</summary>
    public string? RunError { get; private set; }

    /// <summary>True while a start or stop is in flight.</summary>
    public bool ChangingRun { get; private set; }

    public bool RunInProgress => Runs.Any(r => r.State == TidyRunState.Running);

    public bool CanStart => StartKind is not null && !RunInProgress && !ChangingRun;

    public List<TidyProposalRow> Rows { get; private set; } = [];
    public bool Loaded { get; private set; }
    public TidyProposalKind? KindFilter { get; private set; }
    public TidyProposalState? StateFilter { get; private set; } = TidyProposalState.Waiting;

    /// <summary>Why a row's last decision failed, by proposal id.</summary>
    public Dictionary<int, string> RowErrors { get; } = [];

    /// <summary>Proposals with a decision in flight, so the page can disable
    /// their buttons against a double click.</summary>
    public HashSet<int> DecidingIds { get; } = [];

    /// <summary>True while "accept all shown" runs.</summary>
    public bool AcceptingAll { get; private set; }

    public List<TidyProposalRow> WaitingShown => Rows.Where(r => r.State == TidyProposalState.Waiting).ToList();

    /// <summary>"Accept all shown" waits for any single decision in flight, and
    /// a single decision waits for it.</summary>
    public bool CanAcceptAll => WaitingShown.Count > 0 && !AcceptingAll && DecidingIds.Count == 0;

    public async Task LoadAsync()
    {
        Rows = (await dispatcher.Query(new GetTidyProposals(KindFilter, StateFilter))).ToList();
        Loaded = true;
    }

    /// <summary>Loads the run history and, the first time, picks the first
    /// available kind with its default limits.</summary>
    public async Task LoadRunsAsync()
    {
        Runs = (await dispatcher.Query(new GetTidyRuns(pricing.Prices))).ToList();
        if (StartKind is null && AvailableKinds.Count > 0) SetStartKind(AvailableKinds[0]);
    }

    /// <summary>Reloads the runs; when the run that was running has ended,
    /// reloads the proposals too, since it may have added some.</summary>
    public async Task RefreshRunsAsync()
    {
        var wasRunning = RunInProgress;
        await LoadRunsAsync();
        if (wasRunning && !RunInProgress) await LoadAsync();
    }

    /// <summary>Picks the kind to start and offers the limits of its last run,
    /// or a pilot of <see cref="TidyRunDefaults.PilotBookLimit"/> books when it
    /// has never run.</summary>
    public void SetStartKind(TidyProposalKind kind)
    {
        StartKind = kind;
        var last = Runs.FirstOrDefault(r => r.Kind == kind);
        StartBookLimit = last?.BookLimit ?? TidyRunDefaults.PilotBookLimit;
        StartDollarLimit = last is null ? TidyRunDefaults.FirstDollarLimit : last.DollarLimit;
    }

    public async Task StartRunAsync()
    {
        if (!CanStart) return;
        if (StartDollarLimit is not null && pricing.DollarLimitRefusal() is { } refusal)
        {
            RunError = refusal;
            return;
        }
        var kind = StartKind!.Value;
        await ChangeRunAsync(() => dispatcher.Send(new StartTidyRun(kind, StartDollarLimit, StartBookLimit)));
    }

    public Task StopRunAsync(int runId) => ChangeRunAsync(() => dispatcher.Send(new StopTidyRun(runId)));

    private async Task ChangeRunAsync(Func<Task> change)
    {
        if (ChangingRun) return;
        ChangingRun = true;
        try
        {
            // The refusal belongs to the runs panel, not the proposal list.
            var changed = await DispatchAsync(change);
            RunError = changed ? null : Error;
            Error = null;
            await LoadRunsAsync();
        }
        finally
        {
            ChangingRun = false;
        }
    }

    public async Task SetKindAsync(TidyProposalKind? kind)
    {
        KindFilter = kind;
        RowErrors.Clear();
        await LoadAsync();
    }

    public async Task SetStateAsync(TidyProposalState? state)
    {
        StateFilter = state;
        RowErrors.Clear();
        await LoadAsync();
    }

    public Task AcceptAsync(int id) => DecideAsync(id, () => dispatcher.Send(new AcceptTidyProposal(id)));

    public Task RejectAsync(int id) => DecideAsync(id, () => dispatcher.Send(new RejectTidyProposal(id)));

    /// <summary>Accepts every waiting proposal shown, one result each, and
    /// returns how many were accepted. One that failed keeps its row and shows
    /// why.</summary>
    public async Task<int> AcceptAllShownAsync()
    {
        var ids = WaitingShown.Select(r => r.Id).ToList();
        if (!CanAcceptAll) return 0;

        AcceptingAll = true;
        try
        {
            var results = await DispatchAsync(() => dispatcher.Send(new AcceptTidyProposals(ids)));
            var accepted = 0;
            foreach (var result in results ?? [])
            {
                if (result.Succeeded)
                {
                    RowErrors.Remove(result.Id);
                    accepted++;
                }
                else
                {
                    RowErrors[result.Id] = result.Error ?? "The proposal could not be accepted.";
                }
            }
            await LoadAsync();
            return accepted;
        }
        finally
        {
            AcceptingAll = false;
        }
    }

    private async Task DecideAsync(int id, Func<Task<TidyDecisionResult>> decide)
    {
        if (AcceptingAll || !DecidingIds.Add(id)) return;
        try
        {
            var result = await DispatchAsync(decide);
            if (result is { Succeeded: false })
            {
                RowErrors[id] = result.Error ?? "The proposal could not be decided.";
                return;
            }

            RowErrors.Remove(id);
            await LoadAsync();
        }
        finally
        {
            DecidingIds.Remove(id);
        }
    }

    public static string KindLabel(TidyProposalKind kind) => kind switch
    {
        TidyProposalKind.BookGenres => "Book genres",
        TidyProposalKind.GenreMerge => "Genre merge",
        TidyProposalKind.GenreRename => "Genre rename",
        TidyProposalKind.MissingWorks => "Missing works",
        TidyProposalKind.Cover => "Cover",
        TidyProposalKind.WorkSynopsisLookup => "Synopsis from the catalogues",
        TidyProposalKind.WorkSynopsisTidy => "Tidy catalogue synopses",
        TidyProposalKind.WorkSynopsisSuggest => "Suggest missing synopses",
        TidyProposalKind.BookSynopsisSuggest => "Suggest book synopses",
        TidyProposalKind.AuthorGenreSpread => "Genre on all of an author's works",
        _ => kind.ToString(),
    };

    public static string StateLabel(TidyProposalState state) => state.ToString();

    public static string RunStateLabel(TidyRunState state) => state.ToString();

    /// <summary>"12 of 50 books".</summary>
    public static string BooksLabel(TidyRunRow run) =>
        string.Create(CultureInfo.InvariantCulture, $"{run.BooksExamined} of {run.BookLimit} books");

    /// <summary>"$0.0042 of $1.00", or "$0.0042, no limit" for a run without a
    /// dollar limit: the spend to the hundredth of a cent, since one call costs
    /// fractions of one.</summary>
    public static string SpendLabel(TidyRunRow run) => run.DollarLimit is { } limit
        ? string.Create(CultureInfo.InvariantCulture, $"${run.SpentUsd:0.00##} of ${limit:0.00}")
        : string.Create(CultureInfo.InvariantCulture, $"${run.SpentUsd:0.00##}, no limit");

    /// <summary>"1,234 in / 567 out tokens, about $0.42"; with models that have
    /// no price, "..., about $0.42 (not priced: a, b)", or when nothing priced
    /// was used, "... tokens, not priced: a".</summary>
    public static string UsageLabel(TidyRunRow run)
    {
        var text = string.Format(CultureInfo.InvariantCulture, "{0:N0} in / {1:N0} out tokens", run.InputTokens, run.OutputTokens);
        var unpriced = run.UnpricedModels.Count > 0 ? string.Join(", ", run.UnpricedModels) : null;
        if (unpriced is not null && run.SpentUsd == 0) return $"{text}, not priced: {unpriced}";
        text += string.Format(CultureInfo.InvariantCulture, ", about ${0:0.00}", run.SpentUsd);
        return unpriced is null ? text : $"{text} (not priced: {unpriced})";
    }

    public static string ConfidenceLabel(int confidence) => $"{confidence}%";
}
