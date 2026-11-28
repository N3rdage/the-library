using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>Fails every run still running that started before
/// <see cref="StartedBefore"/>, with the reason <see cref="Reason"/>, and
/// returns how many. The runner sends it with its process's start time, so a
/// run the process that ran it left behind never stays running, and a run
/// started in this process is left alone.</summary>
public sealed record FailInterruptedTidyRuns(DateTime StartedBefore) : ICommand<int>
{
    public const string Reason = "Interrupted by an app restart";
}

public sealed class FailInterruptedTidyRunsHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<FailInterruptedTidyRuns, int>
{
    public async Task<int> HandleAsync(FailInterruptedTidyRuns command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var interrupted = await db.TidyRuns
            .Where(r => r.State == TidyRunState.Running && r.StartedAt < command.StartedBefore)
            .ToListAsync(ct);
        if (interrupted.Count == 0) return 0;

        var now = DateTime.UtcNow;
        foreach (var run in interrupted) run.Fail(FailInterruptedTidyRuns.Reason, now);
        await db.SaveChangesAsync(ct);
        return interrupted.Count;
    }
}
