using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BookTracker.Application.Tidy;

/// <summary>
/// Accepting one proposal, shared by <see cref="AcceptTidyProposalHandler"/>
/// and <see cref="AcceptTidyProposalsHandler"/> so the single accept and
/// "accept all shown" cannot drift apart. The two differ only in what an
/// unknown id means, so that is left to them: <see cref="AcceptAsync"/>
/// returns null for it.
/// </summary>
internal static class TidyProposalAcceptance
{
    /// <summary>The appliers keyed by kind. Throws when two claim the same
    /// kind, which is a wiring mistake rather than something to pick
    /// between.</summary>
    public static IReadOnlyDictionary<TidyProposalKind, ITidyProposalApplier> ByKind(IEnumerable<ITidyProposalApplier> appliers) =>
        appliers.ToDictionary(a => a.Kind);

    /// <summary>
    /// Runs the applier for proposal <paramref name="id"/>'s kind and, only
    /// when it returns, marks the proposal accepted. A proposal already decided
    /// or with no applier for its kind is a failure result and nothing is
    /// called. An applier that refuses with a domain rule or a missing record
    /// gives a failure result with that message; one that throws anything else
    /// is logged and gives a failure result with a plain message. Either way the
    /// proposal stays waiting to be tried again or rejected.
    /// Cancellation is not a failure and propagates. Null when there is no
    /// such proposal.
    /// </summary>
    /// <remarks>
    /// The applier dispatches its commands on their own contexts, so its change
    /// and this save are two transactions: if this save fails after the applier
    /// succeeded, the change stands and the proposal still waits. Appliers make
    /// their changes so that applying twice leaves the same result.
    /// </remarks>
    public static async Task<TidyDecisionResult?> AcceptAsync(
        IDbContextFactory<BookTrackerDbContext> dbFactory,
        IReadOnlyDictionary<TidyProposalKind, ITidyProposalApplier> appliers,
        ILogger logger,
        int id,
        CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var proposal = await db.TidyProposals.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (proposal is null) return null;

        if (proposal.State != TidyProposalState.Waiting)
            return TidyDecisionResult.Failure(id, AlreadyDecided(proposal.State));

        if (!appliers.TryGetValue(proposal.Kind, out var applier))
            return TidyDecisionResult.Failure(id, $"There is no applier for {proposal.Kind} proposals yet.");

        try
        {
            await applier.ApplyAsync(
                new TidyProposalToApply(proposal.Id, proposal.Kind, proposal.SubjectKey, proposal.Payload), ct);
        }
        catch (Exception ex) when (ex is DomainRuleException or NotFoundException)
        {
            return TidyDecisionResult.Failure(id, ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Applying tidy-up proposal {ProposalId} ({Kind}) failed", proposal.Id, proposal.Kind);
            return TidyDecisionResult.Failure(id, TidyDecisionResult.ApplyFailed);
        }

        proposal.Accept(DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        return TidyDecisionResult.Success(id);
    }

    public static string AlreadyDecided(TidyProposalState state) =>
        $"This proposal has already been {state.ToString().ToLowerInvariant()}.";
}
