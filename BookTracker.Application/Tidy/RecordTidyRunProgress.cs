using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>The runner's record that a run has examined <paramref name="BookId"/>
/// and spent <paramref name="SpentUsd"/> so far: the book is added to the run's
/// examined books and counted, or, when the run has already recorded it, only
/// the spend is updated. Recorded whatever the run's state, so a book examined
/// while the run was stopped by hand still counts. Throws
/// <see cref="NotFoundException"/> when there is no such run.</summary>
public sealed record RecordTidyRunProgress(int RunId, int BookId, decimal SpentUsd) : ICommand;

public sealed class RecordTidyRunProgressHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<RecordTidyRunProgress>
{
    public async Task HandleAsync(RecordTidyRunProgress command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var run = await db.TidyRuns.FirstOrDefaultAsync(r => r.Id == command.RunId, ct)
            ?? throw new NotFoundException($"Tidy-up run {command.RunId} not found.");

        var recorded = await db.TidyRunExaminedBooks
            .AnyAsync(e => e.TidyRunId == command.RunId && e.BookId == command.BookId, ct);
        if (recorded)
        {
            run.RecordSpend(command.SpentUsd);
        }
        else
        {
            db.TidyRunExaminedBooks.Add(new TidyRunExaminedBook(command.RunId, command.BookId));
            run.RecordExamined(command.SpentUsd);
        }
        await db.SaveChangesAsync(ct);
    }
}
