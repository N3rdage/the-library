using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Data.Models;

namespace BookTracker.Web.ViewModels;

// View model for /tidy: the AI tidy-up proposals of one kind and state (all
// kinds and waiting by default), each accepted or rejected on its own row, or
// every waiting one shown at once. A decision that cannot be made (it was
// decided elsewhere, or the change failed) leaves its message on that row in
// RowErrors and the row where it is; any other decision reloads the list.
public class TidyViewModel(IDispatcher dispatcher) : DispatchingViewModel
{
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

    public async Task LoadAsync()
    {
        Rows = (await dispatcher.Query(new GetTidyProposals(KindFilter, StateFilter))).ToList();
        Loaded = true;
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
        if (ids.Count == 0 || AcceptingAll) return 0;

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
        _ => kind.ToString(),
    };

    public static string StateLabel(TidyProposalState state) => state.ToString();

    public static string ConfidenceLabel(int confidence) => $"{confidence}%";
}
