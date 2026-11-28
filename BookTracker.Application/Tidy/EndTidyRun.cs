using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>The runner ending a run: Finished (no reason), Stopped at a limit
/// or Failed, with the reason. Returns false and changes nothing when the run
/// has already ended, so a run stopped by hand stays stopped. Throws
/// <see cref="NotFoundException"/> when there is no such run and
/// <see cref="DomainRuleException"/> when the outcome is Running or a stop or
/// failure has no reason.</summary>
public sealed record EndTidyRun(int RunId, TidyRunState Outcome, string? Reason = null) : ICommand<bool>;

public sealed class EndTidyRunHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<EndTidyRun, bool>
{
    public async Task<bool> HandleAsync(EndTidyRun command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var run = await db.TidyRuns.FirstOrDefaultAsync(r => r.Id == command.RunId, ct)
            ?? throw new NotFoundException($"Tidy-up run {command.RunId} not found.");
        if (run.State != TidyRunState.Running) return false;

        var now = DateTime.UtcNow;
        switch (command.Outcome)
        {
            case TidyRunState.Finished:
                run.Finish(now);
                break;
            case TidyRunState.Stopped:
                run.Stop(command.Reason ?? string.Empty, now);
                break;
            case TidyRunState.Failed:
                run.Fail(command.Reason ?? string.Empty, now);
                break;
            default:
                throw new DomainRuleException("A run can end only as finished, stopped or failed.");
        }
        await db.SaveChangesAsync(ct);
        return true;
    }
}
