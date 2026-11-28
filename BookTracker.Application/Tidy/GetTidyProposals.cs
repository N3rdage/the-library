using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>
/// Read-model for the /tidy review list: the proposals of one kind and state,
/// or of every kind or state when that filter is null. Ordered by kind, then
/// subject label, then id: the page reviews one kind at a time and the
/// reviewer looks for a book or genre by name, while a run's proposals share
/// near-identical creation times, so newest first would read as no order at
/// all. The applier payload and the fingerprint stay out; only what the
/// reviewer sees crosses the wire.
/// </summary>
public sealed record GetTidyProposals(TidyProposalKind? Kind, TidyProposalState? State) : IQuery<IReadOnlyList<TidyProposalRow>>;

public sealed record TidyProposalRow(
    int Id,
    int RunId,
    TidyProposalKind Kind,
    string SubjectKey,
    string SubjectLabel,
    string CurrentValue,
    string ProposedValue,
    string Reason,
    int Confidence,
    TidyProposalState State,
    DateTime CreatedAt,
    DateTime? DecidedAt);

public sealed class GetTidyProposalsHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetTidyProposals, IReadOnlyList<TidyProposalRow>>
{
    public async Task<IReadOnlyList<TidyProposalRow>> HandleAsync(GetTidyProposals query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var proposals = db.TidyProposals.AsNoTracking();
        if (query.Kind is { } kind) proposals = proposals.Where(p => p.Kind == kind);
        if (query.State is { } state) proposals = proposals.Where(p => p.State == state);

        return await proposals
            .OrderBy(p => p.Kind).ThenBy(p => p.SubjectLabel).ThenBy(p => p.Id)
            .Select(p => new TidyProposalRow(
                p.Id, p.RunId, p.Kind, p.SubjectKey, p.SubjectLabel, p.CurrentValue, p.ProposedValue,
                p.Reason, p.Confidence, p.State, p.CreatedAt, p.DecidedAt))
            .ToListAsync(ct);
    }
}
