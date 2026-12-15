using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Works;

/// <summary>Changes a Work's title and nothing else, provided it still has the
/// title the caller saw (<paramref name="ExpectedTitle"/>, trimmed, compared
/// ordinally). A gone work is a not-found; a title that has changed since is a
/// domain refusal, so a stale suggestion never overwrites an edit.</summary>
public sealed record RenameWork(int WorkId, string ExpectedTitle, string NewTitle) : ICommand;

public sealed class RenameWorkHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<RenameWork>
{
    public async Task HandleAsync(RenameWork command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var work = await db.Works.FirstOrDefaultAsync(w => w.Id == command.WorkId, ct)
            ?? throw new NotFoundException($"Work {command.WorkId} not found.");

        if (!string.Equals(work.Title.Trim(), command.ExpectedTitle.Trim(), StringComparison.Ordinal))
            throw new DomainRuleException("This work's title has changed since the suggestion was made.");

        work.UpdateDetails(command.NewTitle, work.Subtitle);
        await db.SaveChangesAsync(ct);
    }
}
