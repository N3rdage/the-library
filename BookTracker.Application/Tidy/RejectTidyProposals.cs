using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>Rejects each listed proposal in turn, for "reject all" on one
/// book on /tidy: one result per id, in the order given. Each is rejected on
/// its own context, the row staying so the same suggestion is never recorded
/// again; one that fails, an unknown id or an already decided proposal
/// included, is a failure result and the rest still run.</summary>
public sealed record RejectTidyProposals(IReadOnlyList<int> Ids) : ICommand<IReadOnlyList<TidyDecisionResult>>;

public sealed class RejectTidyProposalsHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<RejectTidyProposals, IReadOnlyList<TidyDecisionResult>>
{
    public async Task<IReadOnlyList<TidyDecisionResult>> HandleAsync(RejectTidyProposals command, CancellationToken ct = default)
    {
        var results = new List<TidyDecisionResult>(command.Ids.Count);
        foreach (var id in command.Ids)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var proposal = await db.TidyProposals.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (proposal is null)
            {
                results.Add(TidyDecisionResult.Failure(id, $"Tidy-up proposal {id} not found."));
                continue;
            }
            if (proposal.State != TidyProposalState.Waiting)
            {
                results.Add(TidyDecisionResult.Failure(id, TidyProposalAcceptance.AlreadyDecided(proposal.State)));
                continue;
            }

            proposal.Reject(DateTime.UtcNow);
            await db.SaveChangesAsync(ct);
            results.Add(TidyDecisionResult.Success(id));
        }
        return results;
    }
}
