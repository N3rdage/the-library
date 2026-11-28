using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>Stops a running tidy-up run by hand, with the reason
/// <see cref="Reason"/>; the runner sees it before its next book and makes no
/// more calls for it. Throws <see cref="NotFoundException"/> when there is no
/// such run and <see cref="DomainRuleException"/> when it has already
/// ended.</summary>
public sealed record StopTidyRun(int RunId) : ICommand
{
    public const string Reason = "Stopped by hand";
}

public sealed class StopTidyRunHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<StopTidyRun>
{
    public async Task HandleAsync(StopTidyRun command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var run = await db.TidyRuns.FirstOrDefaultAsync(r => r.Id == command.RunId, ct)
            ?? throw new NotFoundException($"Tidy-up run {command.RunId} not found.");

        run.Stop(StopTidyRun.Reason, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
    }
}
