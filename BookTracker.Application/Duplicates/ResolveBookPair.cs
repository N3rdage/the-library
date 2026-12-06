using BookTracker.Application.Books;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Duplicates;

/// <summary>Resolves a pair of duplicate books with the chosen outcome. The
/// survivor is the book that stays; the other is deleted or merged into it.
/// A refusal stops the steps after it and comes back as an unsuccessful result;
/// a book that is not there is a <see cref="NotFoundException"/> and a survivor
/// outside the pair an <see cref="ArgumentException"/>.</summary>
public sealed record ResolveBookPair(int IdA, int IdB, BookPairOutcome Outcome, int SurvivorId)
    : ICommand<BookPairResolution>;

/// <param name="Success">False when a step was refused, with its message in <paramref name="ErrorMessage"/>.</param>
/// <param name="Message">What was done, for the page to show; null when unsuccessful.</param>
/// <param name="Changed">True when at least one step was written, so the caller's
/// report is stale even after a refusal.</param>
public sealed record BookPairResolution(bool Success, string? ErrorMessage, string? Message, bool Changed);

public sealed class ResolveBookPairHandler(IDbContextFactory<BookTrackerDbContext> dbFactory, IDispatcher dispatcher)
    : ICommandHandler<ResolveBookPair, BookPairResolution>
{
    public async Task<BookPairResolution> HandleAsync(ResolveBookPair command, CancellationToken ct = default)
    {
        var (lower, higher) = await BookPairLookup.LoadAsync(dbFactory, command.IdA, command.IdB, ct);
        return await BookPairResolver.ResolveAsync(dispatcher, lower, higher, command.Outcome, command.SurvivorId, ct);
    }
}

/// <summary>The ordered steps of each outcome, each a dispatch of an existing
/// command. Separate from the handler so the sequence runs without a database.</summary>
public static class BookPairResolver
{
    private const string KeptAsDifferentEditionsNote = "Kept as different editions";

    public static async Task<BookPairResolution> ResolveAsync(
        IDispatcher dispatcher, DuplicateBookView lower, DuplicateBookView higher,
        BookPairOutcome outcome, int survivorId, CancellationToken ct = default)
    {
        if (survivorId != lower.Id && survivorId != higher.Id)
            throw new ArgumentException("The survivor must be one of the pair.", nameof(survivorId));
        var survivor = survivorId == lower.Id ? lower : higher;
        var other = survivorId == lower.Id ? higher : lower;

        var changed = false;
        try
        {
            if (outcome == BookPairOutcome.NotSameBook)
            {
                await dispatcher.Send(new DismissDuplicatePair(DuplicateEntityType.Book, lower.Id, higher.Id, null), ct);
                return Done("Pair dismissed — you can un-ignore it from the Dismissed section.");
            }

            if (outcome == BookPairOutcome.CapturedTwice)
            {
                await dispatcher.Send(new DeleteBook(other.Id), ct);
                return Done($"Deleted the duplicate of “{survivor.Title}” (id {other.Id}).");
            }

            var merge = await dispatcher.Send(new MergeBooks(survivor.Id, other.Id), ct);
            if (!merge.Success) return Failed(merge.ErrorMessage);
            changed = true;

            var plan = BookPairPlan.For(survivor, other);
            if (outcome == BookPairOutcome.SameBookTwoCopies)
            {
                foreach (var m in plan.Merges)
                {
                    var edition = await dispatcher.Send(new MergeEditions(m.WinnerEditionId, m.LoserEditionId), ct);
                    if (!edition.Success) return Failed(edition.ErrorMessage);
                }

                await DismissEditionPairsAsync(dispatcher, plan.DismissalsAfterMerges, ct);
                return Done($"Merged “{other.Title}” into “{survivor.Title}”; {BookPairDescriptions.Plural(plan.Merges.Count, "edition")} merged.");
            }

            await DismissEditionPairsAsync(dispatcher, plan.Dismissals, ct);
            return Done($"Merged “{other.Title}” into “{survivor.Title}”; the editions are kept apart.");
        }
        catch (Exception ex) when (ex is DomainRuleException or NotFoundException)
        {
            return Failed(ex.Message);
        }

        BookPairResolution Done(string message) => new(true, null, message, true);
        BookPairResolution Failed(string? error) => new(false, error, null, changed);
    }

    private static async Task DismissEditionPairsAsync(IDispatcher dispatcher, IReadOnlyList<EditionPairing> pairs, CancellationToken ct)
    {
        foreach (var d in pairs)
        {
            await dispatcher.Send(
                new DismissDuplicatePair(DuplicateEntityType.Edition, d.WinnerEditionId, d.LoserEditionId, KeptAsDifferentEditionsNote), ct);
        }
    }
}

/// <summary>The four outcome descriptions for each of the two books that could
/// survive a pair, so the page can show the one for whatever the user has
/// picked without another request.</summary>
public sealed record GetBookPairOutcomes(int IdA, int IdB) : IQuery<BookPairOutcomes>;

public sealed record BookPairOutcomes(IReadOnlyList<BookPairOutcomeDescription> Descriptions);

public sealed record BookPairOutcomeDescription(int SurvivorId, BookPairOutcome Outcome, string Description);

public sealed class GetBookPairOutcomesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookPairOutcomes, BookPairOutcomes>
{
    public async Task<BookPairOutcomes> HandleAsync(GetBookPairOutcomes query, CancellationToken ct = default)
    {
        var (lower, higher) = await BookPairLookup.LoadAsync(dbFactory, query.IdA, query.IdB, ct);
        var descriptions = new List<BookPairOutcomeDescription>();
        foreach (var (survivor, other) in new[] { (lower, higher), (higher, lower) })
        {
            foreach (var outcome in Enum.GetValues<BookPairOutcome>())
            {
                descriptions.Add(new BookPairOutcomeDescription(survivor.Id, outcome, BookPairDescriptions.Describe(outcome, survivor, other)));
            }
        }

        return new BookPairOutcomes(descriptions);
    }
}

internal static class BookPairLookup
{
    /// <summary>The two books in the collection, lower id first.</summary>
    public static async Task<(DuplicateBookView Lower, DuplicateBookView Higher)> LoadAsync(
        IDbContextFactory<BookTrackerDbContext> dbFactory, int idA, int idB, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await DuplicateBookRows.ProjectAsync(db.Books.InCollection().Where(b => b.Id == idA || b.Id == idB), ct);
        var views = rows.OrderBy(r => r.Id).Select(r => r.ToView()).ToList();
        if (idA == idB || views.Count != 2)
            throw new NotFoundException($"Books {idA} and {idB} were not both found.");
        return (views[0], views[1]);
    }
}
