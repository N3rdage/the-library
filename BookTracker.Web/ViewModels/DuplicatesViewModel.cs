using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Duplicates;
using BookTracker.Data.Models;

namespace BookTracker.Web.ViewModels;

/// <summary>What the user decides about an active pair of books.</summary>
public enum BookPairOutcome
{
    /// <summary>Delete one book; the other stays.</summary>
    CapturedTwice,
    /// <summary>One book, one edition, two copies.</summary>
    SameBookTwoCopies,
    /// <summary>One book with the editions kept apart.</summary>
    DifferentEditions,
    /// <summary>Dismiss the pair.</summary>
    NotSameBook
}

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

    /// <summary>The one line shown before the user confirms a book-pair outcome.</summary>
    public static string DescribeBookPairOutcome(BookPairOutcome outcome, DuplicateBookView survivor, DuplicateBookView other)
    {
        var plan = BookPairPlan.For(survivor, other);
        return outcome switch
        {
            BookPairOutcome.CapturedTwice =>
                $"Deletes the other book (id {other.Id}, {Plural(other.EditionCount, "edition")}, {Plural(other.CopyCount, "copy", "copies")}) and keeps “{survivor.Title}” as it is.",
            BookPairOutcome.SameBookTwoCopies => $"{DescribeSameBook(survivor, other, plan)} {MergeFillsIn}",
            BookPairOutcome.DifferentEditions =>
                $"Keeps “{survivor.Title}” and moves the other book's {Plural(other.EditionCount, "edition")} onto it as separate editions"
                + (plan.Dismissals.Count == 0
                    ? "."
                    : $"; {Plural(plan.Dismissals.Count, "pair")} that look alike will be marked as different so they are not flagged again.")
                + $" {MergeFillsIn}",
            _ => "Marks the pair as not the same book; both stay as they are. You can un-ignore it later."
        };
    }

    private const string MergeFillsIn =
        "The other book's works and tags are added, and its notes, cover, synopsis, rating and series fill any of those the kept book has blank.";

    private static string DescribeSameBook(DuplicateBookView survivor, DuplicateBookView other, BookPairPlan plan)
    {
        if (plan.Merges.Count == 0)
        {
            return $"Keeps “{survivor.Title}”. None of the other book's {Plural(other.EditionCount, "edition")} is the same printing as one of its editions, "
                + "so they all move across and stay separate.";
        }

        var winnerEditions = survivor.Editions.ToDictionary(e => e.Id);
        var loserEditions = other.Editions.ToDictionary(e => e.Id);
        var copies = plan.Merges.Sum(m => winnerEditions[m.WinnerEditionId].CopyLabels.Count + loserEditions[m.LoserEditionId].CopyLabels.Count);
        var separate = other.Editions.Count - plan.Merges.Count;
        var line = $"Keeps “{survivor.Title}”; its {plan.Merges.Count} edition{(plan.Merges.Count == 1 ? "" : "s")} and the other's {Plural(plan.Merges.Count, "edition")} "
            + $"become {(plan.Merges.Count == 1 ? "one edition" : $"{plan.Merges.Count} editions")} with {Plural(copies, "copy", "copies")}.";
        return separate == 0
            ? line
            : $"{line} {Plural(separate, "edition")} stay{(separate == 1 ? "s" : "")} separate because {(separate == 1 ? "it is a different printing" : "they are different printings")}.";
    }

    private static string Plural(int count, string singular, string? plural = null) =>
        $"{count} {(count == 1 ? singular : plural ?? singular + "s")}";

    /// <summary>Resolves a book pair with the chosen outcome. The survivor is the
    /// book that stays; the other is deleted or merged into it. Each step is a
    /// dispatch of an existing command, in order, and a refusal stops the rest.</summary>
    public async Task ResolveBookPairAsync(BookDuplicatePair pair, BookPairOutcome outcome, int survivorId)
    {
        SuccessMessage = null;
        if (outcome == BookPairOutcome.NotSameBook)
        {
            await DismissAsync(DuplicateEntityType.Book, pair.Lower.Id, pair.Higher.Id);
            return;
        }

        if (survivorId != pair.Lower.Id && survivorId != pair.Higher.Id)
            throw new ArgumentException("The survivor must be one of the pair.", nameof(survivorId));
        var survivor = survivorId == pair.Lower.Id ? pair.Lower : pair.Higher;
        var other = survivorId == pair.Lower.Id ? pair.Higher : pair.Lower;

        if (outcome == BookPairOutcome.CapturedTwice)
        {
            if (!await DispatchAsync(() => dispatcher.Send(new DeleteBook(other.Id)))) return;
            SuccessMessage = $"Deleted the duplicate of “{survivor.Title}” (id {other.Id}).";
            await LoadAsync();
            return;
        }

        var merge = await DispatchAsync(() => dispatcher.Send(new MergeBooks(survivor.Id, other.Id)));
        if (merge is null) return;
        if (!merge.Success)
        {
            Error = merge.ErrorMessage;
            return;
        }

        var plan = BookPairPlan.For(survivor, other);
        if (outcome == BookPairOutcome.SameBookTwoCopies)
        {
            foreach (var m in plan.Merges)
            {
                var edition = await DispatchAsync(() => dispatcher.Send(new MergeEditions(m.WinnerEditionId, m.LoserEditionId)));
                if (edition is { Success: true }) continue;
                if (edition is not null) Error = edition.ErrorMessage;
                await ReloadKeepingErrorAsync();
                return;
            }

            if (!await DismissEditionPairsAsync(plan.DismissalsAfterMerges)) return;

            SuccessMessage = $"Merged “{other.Title}” into “{survivor.Title}”; {Plural(plan.Merges.Count, "edition")} merged.";
        }
        else
        {
            if (!await DismissEditionPairsAsync(plan.Dismissals)) return;

            SuccessMessage = $"Merged “{other.Title}” into “{survivor.Title}”; the editions are kept apart.";
        }

        await LoadAsync();
    }

    private const string KeptAsDifferentEditionsNote = "Kept as different editions";

    // Dismisses each edition pair; on a refusal reloads keeping the error and
    // returns false so the caller stops.
    private async Task<bool> DismissEditionPairsAsync(IReadOnlyList<EditionPairing> pairs)
    {
        foreach (var d in pairs)
        {
            if (await DispatchAsync(() => dispatcher.Send(
                    new DismissDuplicatePair(DuplicateEntityType.Edition, d.WinnerEditionId, d.LoserEditionId, KeptAsDifferentEditionsNote))))
                continue;
            await ReloadKeepingErrorAsync();
            return false;
        }

        return true;
    }

    // The books are already merged when a later step refuses, so the page still
    // needs the fresh report, and the reload's own dispatches must not wipe the error.
    private async Task ReloadKeepingErrorAsync()
    {
        var error = Error;
        await LoadAsync();
        Error = error;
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
