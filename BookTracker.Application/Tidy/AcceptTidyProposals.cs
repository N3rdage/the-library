using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BookTracker.Application.Tidy;

/// <summary>Accepts each listed proposal in turn, for "accept all shown" on
/// /tidy: one result per id, in the order given. Each is accepted exactly as
/// <see cref="AcceptTidyProposal"/> would, on its own context; one that fails,
/// an unknown id included, is a failure result and the rest still run.</summary>
public sealed record AcceptTidyProposals(IReadOnlyList<int> Ids) : ICommand<IReadOnlyList<TidyDecisionResult>>;

public sealed class AcceptTidyProposalsHandler(
    IDbContextFactory<BookTrackerDbContext> dbFactory,
    IEnumerable<ITidyProposalApplier> appliers,
    ILogger<AcceptTidyProposalsHandler> logger)
    : ICommandHandler<AcceptTidyProposals, IReadOnlyList<TidyDecisionResult>>
{
    private readonly IReadOnlyDictionary<TidyProposalKind, ITidyProposalApplier> _appliers =
        TidyProposalAcceptance.ByKind(appliers);

    public async Task<IReadOnlyList<TidyDecisionResult>> HandleAsync(AcceptTidyProposals command, CancellationToken ct = default)
    {
        var results = new List<TidyDecisionResult>(command.Ids.Count);
        foreach (var id in command.Ids)
        {
            results.Add(await TidyProposalAcceptance.AcceptAsync(dbFactory, _appliers, logger, id, ct)
                ?? TidyDecisionResult.Failure(id, $"Tidy-up proposal {id} not found."));
        }
        return results;
    }
}
