using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>The runner's record of how far a run has got: books examined and
/// dollars spent so far. Recorded whatever the run's state, so a book examined
/// while the run was stopped by hand still counts. Throws
/// <see cref="NotFoundException"/> when there is no such run.</summary>
public sealed record RecordTidyRunProgress(int RunId, int BooksExamined, decimal SpentUsd) : ICommand;

public sealed class RecordTidyRunProgressHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<RecordTidyRunProgress>
{
    public async Task HandleAsync(RecordTidyRunProgress command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var run = await db.TidyRuns.FirstOrDefaultAsync(r => r.Id == command.RunId, ct)
            ?? throw new NotFoundException($"Tidy-up run {command.RunId} not found.");

        run.RecordProgress(command.BooksExamined, command.SpentUsd);
        await db.SaveChangesAsync(ct);
    }
}
