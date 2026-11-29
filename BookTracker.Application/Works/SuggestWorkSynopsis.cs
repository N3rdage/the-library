using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Works;

/// <summary>Fills a Work's empty synopsis with an AI-written suggestion,
/// recorded as Ai, through <see cref="Work.SuggestSynopsis"/>. Throws
/// <see cref="NotFoundException"/> when the Work is gone, and
/// <see cref="DomainRuleException"/> when it has gained a synopsis since the
/// suggestion was made (<see cref="Gained"/>) or the text is blank.</summary>
public sealed record SuggestWorkSynopsis(int WorkId, string Text) : ICommand;

public sealed class SuggestWorkSynopsisHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<SuggestWorkSynopsis>
{
    public const string Gained = "This work has gained a synopsis since the suggestion was made, so it was left alone.";

    public async Task HandleAsync(SuggestWorkSynopsis command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var work = await db.Works.FirstOrDefaultAsync(w => w.Id == command.WorkId, ct)
            ?? throw new NotFoundException($"Work {command.WorkId} not found.");

        if (work.Synopsis is not null || work.SynopsisSource != SynopsisSource.None)
            throw new DomainRuleException(Gained);

        work.SuggestSynopsis(command.Text);

        await db.SaveChangesAsync(ct);
    }
}
