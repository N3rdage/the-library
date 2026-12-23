using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>The subject keys of every proposal of one kind on record, waiting,
/// accepted or rejected. For a kind whose payload is fixed by its subject, a
/// key in this set means the suggestion would not be recorded again, so a
/// strategy can leave it out before it takes a place in the run's book
/// limit.</summary>
public sealed record GetTidyProposalSubjectKeys(TidyProposalKind Kind) : IQuery<IReadOnlySet<string>>;

public sealed class GetTidyProposalSubjectKeysHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetTidyProposalSubjectKeys, IReadOnlySet<string>>
{
    public async Task<IReadOnlySet<string>> HandleAsync(GetTidyProposalSubjectKeys query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var keys = await db.TidyProposals.AsNoTracking()
            .Where(p => p.Kind == query.Kind)
            .Select(p => p.SubjectKey)
            .ToListAsync(ct);
        return keys.ToHashSet(StringComparer.Ordinal);
    }
}
