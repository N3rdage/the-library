using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>Rejects one waiting tidy-up proposal. The row stays, so the same
/// suggestion is never recorded again. An already decided proposal is a
/// failure result; throws <see cref="NotFoundException"/> when there is no
/// such proposal.</summary>
public sealed record RejectTidyProposal(int Id) : ICommand<TidyDecisionResult>;

public sealed class RejectTidyProposalHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<RejectTidyProposal, TidyDecisionResult>
{
    public async Task<TidyDecisionResult> HandleAsync(RejectTidyProposal command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var proposal = await db.TidyProposals.FirstOrDefaultAsync(p => p.Id == command.Id, ct)
            ?? throw new NotFoundException($"Tidy-up proposal {command.Id} not found.");

        if (proposal.State != TidyProposalState.Waiting)
            return TidyDecisionResult.Failure(command.Id, TidyProposalAcceptance.AlreadyDecided(proposal.State));

        proposal.Reject(DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        return TidyDecisionResult.Success(command.Id);
    }
}
