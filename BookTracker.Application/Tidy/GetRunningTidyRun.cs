using BookTracker.Application.Ai;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>The run that is running, or null when none is, as the run history
/// shows it with the given prices. There is at most one
/// (<see cref="StartTidyRun"/> refuses a second); should there be more, the
/// earliest started is returned.</summary>
public sealed record GetRunningTidyRun(IReadOnlyDictionary<string, AiModelPrice> Prices) : IQuery<TidyRunRow?>;

public sealed class GetRunningTidyRunHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetRunningTidyRun, TidyRunRow?>
{
    public async Task<TidyRunRow?> HandleAsync(GetRunningTidyRun query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var running = db.TidyRuns
            .Where(r => r.State == TidyRunState.Running)
            .OrderBy(r => r.StartedAt).ThenBy(r => r.Id)
            .Take(1);
        var rows = await GetTidyRunsHandler.ReadRowsAsync(db, running, query.Prices, ct);
        return rows.FirstOrDefault();
    }
}
