using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>The ids of the books run <paramref name="RunId"/> has examined, as
/// recorded by <see cref="RecordTidyRunProgress"/>; empty for a run that has
/// examined none or does not exist.</summary>
public sealed record GetTidyRunExaminedBookIds(int RunId) : IQuery<IReadOnlySet<int>>;

public sealed class GetTidyRunExaminedBookIdsHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetTidyRunExaminedBookIds, IReadOnlySet<int>>
{
    public async Task<IReadOnlySet<int>> HandleAsync(GetTidyRunExaminedBookIds query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        return await db.TidyRunExaminedBooks
            .AsNoTracking()
            .Where(e => e.TidyRunId == query.RunId)
            .Select(e => e.BookId)
            .ToHashSetAsync(ct);
    }
}
