using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BookTracker.Application.Tidy;

/// <summary>Accepts one waiting tidy-up proposal: its kind's applier makes the
/// change, then the proposal is marked accepted. Already decided, no applier
/// for the kind, or an applier that fails come back as a failure result with
/// the proposal unchanged (see <see cref="TidyProposalAcceptance.AcceptAsync"/>).
/// Throws <see cref="NotFoundException"/> when there is no such
/// proposal.</summary>
public sealed record AcceptTidyProposal(int Id) : ICommand<TidyDecisionResult>;

public sealed class AcceptTidyProposalHandler(
    IDbContextFactory<BookTrackerDbContext> dbFactory,
    IEnumerable<ITidyProposalApplier> appliers,
    ILogger<AcceptTidyProposalHandler> logger)
    : ICommandHandler<AcceptTidyProposal, TidyDecisionResult>
{
    private readonly IReadOnlyDictionary<TidyProposalKind, ITidyProposalApplier> _appliers =
        TidyProposalAcceptance.ByKind(appliers);

    public async Task<TidyDecisionResult> HandleAsync(AcceptTidyProposal command, CancellationToken ct = default) =>
        await TidyProposalAcceptance.AcceptAsync(dbFactory, _appliers, logger, command.Id, ct)
        ?? throw new NotFoundException($"Tidy-up proposal {command.Id} not found.");
}
