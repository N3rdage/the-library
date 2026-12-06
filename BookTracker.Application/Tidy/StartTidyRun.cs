using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>Starts a tidy-up run of one kind under a book limit and, unless
/// <see cref="DollarLimit"/> is null, a dollar limit, and returns its id; the
/// runner picks it up within a few seconds. Throws
/// <see cref="DomainRuleException"/> when a run is already running (one at a
/// time) or a limit breaks a rule of <see cref="TidyRun.Start"/>.</summary>
public sealed record StartTidyRun(TidyProposalKind Kind, decimal? DollarLimit, int BookLimit) : ICommand<int>;

public sealed class StartTidyRunHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<StartTidyRun, int>
{
    public async Task<int> HandleAsync(StartTidyRun command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.TidyRuns.AnyAsync(r => r.State == TidyRunState.Running, ct))
            throw new DomainRuleException("A tidy-up run is already running; stop it or let it end first.");

        var run = TidyRun.Start(command.Kind, command.DollarLimit, command.BookLimit, DateTime.UtcNow);
        db.TidyRuns.Add(run);
        await db.SaveChangesAsync(ct);
        return run.Id;
    }
}
