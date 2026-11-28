using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>One suggestion from a tidy-up run, before it is recorded. The
/// fields are those of <see cref="TidyProposal.Create"/>; the fingerprint is
/// computed there, never supplied.</summary>
public sealed record NewTidyProposal(
    TidyProposalKind Kind,
    string SubjectKey,
    string SubjectLabel,
    string? CurrentValue,
    string ProposedValue,
    string Payload,
    string Reason,
    int Confidence);

/// <summary>
/// Records a run's suggestions as waiting proposals and returns how many it
/// recorded. Skipped: one whose fingerprint (kind, subject key, payload) is
/// already on record for its kind in any state, so a rejected suggestion never
/// comes back; one whose kind and subject already have a waiting proposal; and,
/// within the batch, any after the first for the same kind and subject.
/// Throws <see cref="NotFoundException"/> when there is no run
/// <see cref="RunId"/>, and <see cref="DomainRuleException"/> (recording
/// nothing) when a suggestion breaks a rule of <see cref="TidyProposal.Create"/>.
/// </summary>
public sealed record RecordTidyProposals(int RunId, IReadOnlyList<NewTidyProposal> Proposals) : ICommand<int>;

public sealed class RecordTidyProposalsHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<RecordTidyProposals, int>
{
    public async Task<int> HandleAsync(RecordTidyProposals command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await db.TidyRuns.AnyAsync(r => r.Id == command.RunId, ct))
            throw new NotFoundException($"Tidy-up run {command.RunId} not found.");

        var now = DateTime.UtcNow;
        var candidates = command.Proposals
            .Select(p => TidyProposal.Create(
                command.RunId, p.Kind, p.SubjectKey, p.SubjectLabel, p.CurrentValue,
                p.ProposedValue, p.Payload, p.Reason, p.Confidence, now))
            .ToList();
        if (candidates.Count == 0) return 0;

        // Two lookups by the batch's values, matched on kind in memory: the
        // batch is small and holds few kinds, and the indexes lead with kind.
        var fingerprints = candidates.Select(c => c.Fingerprint).Distinct().ToList();
        var subjectKeys = candidates.Select(c => c.SubjectKey).Distinct().ToList();

        var known = (await db.TidyProposals
                .Where(p => fingerprints.Contains(p.Fingerprint))
                .Select(p => new { p.Kind, p.Fingerprint })
                .ToListAsync(ct))
            .Select(p => (p.Kind, p.Fingerprint))
            .ToHashSet();
        var waiting = (await db.TidyProposals
                .Where(p => p.State == TidyProposalState.Waiting && subjectKeys.Contains(p.SubjectKey))
                .Select(p => new { p.Kind, p.SubjectKey })
                .ToListAsync(ct))
            .Select(p => (p.Kind, p.SubjectKey))
            .ToHashSet();

        var recorded = 0;
        foreach (var candidate in candidates)
        {
            if (known.Contains((candidate.Kind, candidate.Fingerprint))) continue;
            // Adding the subject here is what dedupes the batch: a later
            // candidate for the same kind and subject finds it taken.
            if (!waiting.Add((candidate.Kind, candidate.SubjectKey))) continue;

            db.TidyProposals.Add(candidate);
            recorded++;
        }

        if (recorded > 0) await db.SaveChangesAsync(ct);
        return recorded;
    }
}
