using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>The run that is running, or null when none is. There is at most
/// one (<see cref="StartTidyRun"/> refuses a second); should there be more, the
/// earliest started is returned.</summary>
public sealed record GetRunningTidyRun : IQuery<TidyRunRow?>;

public sealed class GetRunningTidyRunHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetRunningTidyRun, TidyRunRow?>
{
    public async Task<TidyRunRow?> HandleAsync(GetRunningTidyRun query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        return await db.TidyRuns
            .AsNoTracking()
            .Where(r => r.State == TidyRunState.Running)
            .OrderBy(r => r.StartedAt).ThenBy(r => r.Id)
            .Select(GetTidyRunsHandler.ToRow)
            .FirstOrDefaultAsync(ct);
    }
}
