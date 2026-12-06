using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Duplicates;
using BookTracker.Data.Models;

namespace BookTracker.Web.ViewModels;

// Backs the /duplicates page. Holds the most recent detection report and
// exposes Dismiss / Un-ignore and the book-pair outcomes; the page reloads the
// report after each mutation (recompute-on-demand, no caching by design).
public class DuplicatesViewModel(IDispatcher dispatcher) : DispatchingViewModel
{
    public bool Loading { get; private set; } = true;
    public DuplicateReport? Report { get; private set; }
    public DuplicateEntityType ActiveTab { get; set; } = DuplicateEntityType.Author;
    public string? SuccessMessage { get; set; }

    public async Task LoadAsync()
    {
        Loading = true;
        await DispatchAsync(() => dispatcher.Send(new SweepOrphanedDismissals()));
        Report = await dispatcher.Query(new GetDuplicateReport());
        Loading = false;
    }

    public async Task DismissAsync(DuplicateEntityType type, int idA, int idB, string? note = null)
    {
        SuccessMessage = null;
        if (!await DispatchAsync(() => dispatcher.Send(new DismissDuplicatePair(type, idA, idB, note)))) return;
        SuccessMessage = "Pair dismissed — you can un-ignore it from the Dismissed section.";
        await LoadAsync();
    }

    /// <summary>Resolves a book pair with the chosen outcome; the survivor is the
    /// book that stays. A refusal shows in <see cref="DispatchingViewModel.Error"/>,
    /// and the report reloads when an earlier step already changed something.</summary>
    public async Task ResolveBookPairAsync(BookDuplicatePair pair, BookPairOutcome outcome, int survivorId)
    {
        SuccessMessage = null;
        var result = await DispatchAsync(() => dispatcher.Send(new ResolveBookPair(pair.Lower.Id, pair.Higher.Id, outcome, survivorId)));
        if (result is null) return;
        if (result.Success)
        {
            SuccessMessage = result.Message;
            await LoadAsync();
            return;
        }

        // The books are already merged when a later step refuses, so the page still
        // needs the fresh report, and the reload's own dispatches must not wipe the error.
        Error = result.ErrorMessage;
        if (!result.Changed) return;
        await LoadAsync();
        Error = result.ErrorMessage;
    }

    public async Task UnignoreAsync(int ignoredDuplicateId)
    {
        SuccessMessage = null;
        if (!await DispatchAsync(() => dispatcher.Send(new RestoreDismissedDuplicate(ignoredDuplicateId)))) return;
        SuccessMessage = "Pair un-ignored — back in the active list.";
        await LoadAsync();
    }

    public IReadOnlyList<AuthorDuplicatePair> ActiveAuthorPairs =>
        Report?.Authors.Where(p => p.Dismissed is null).ToList() ?? [];
    public IReadOnlyList<AuthorDuplicatePair> DismissedAuthorPairs =>
        Report?.Authors.Where(p => p.Dismissed is not null).ToList() ?? [];

    public IReadOnlyList<WorkDuplicatePair> ActiveWorkPairs =>
        Report?.Works.Where(p => p.Dismissed is null).ToList() ?? [];
    public IReadOnlyList<WorkDuplicatePair> DismissedWorkPairs =>
        Report?.Works.Where(p => p.Dismissed is not null).ToList() ?? [];

    public IReadOnlyList<BookDuplicatePair> ActiveBookPairs =>
        Report?.Books.Where(p => p.Dismissed is null).ToList() ?? [];
    public IReadOnlyList<BookDuplicatePair> DismissedBookPairs =>
        Report?.Books.Where(p => p.Dismissed is not null).ToList() ?? [];

    public IReadOnlyList<EditionDuplicatePair> ActiveEditionPairs =>
        Report?.Editions.Where(p => p.Dismissed is null).ToList() ?? [];
    public IReadOnlyList<EditionDuplicatePair> DismissedEditionPairs =>
        Report?.Editions.Where(p => p.Dismissed is not null).ToList() ?? [];

    public int ActiveCount(DuplicateEntityType t) => t switch
    {
        DuplicateEntityType.Author => ActiveAuthorPairs.Count,
        DuplicateEntityType.Work => ActiveWorkPairs.Count,
        DuplicateEntityType.Book => ActiveBookPairs.Count,
        DuplicateEntityType.Edition => ActiveEditionPairs.Count,
        _ => 0
    };
}
