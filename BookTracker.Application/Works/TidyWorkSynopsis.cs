using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Works;

/// <summary>Replaces a Work's catalogue synopsis with a tidied version of it,
/// recorded as Ai, through <see cref="Work.TidySynopsis"/>, provided the
/// stored synopsis is still <see cref="Before"/> (line endings normalised,
/// trimmed, compared ordinally). Throws <see cref="NotFoundException"/> when
/// the Work is gone, and <see cref="DomainRuleException"/> when the synopsis
/// has changed since, its source is not a catalogue, or the text is
/// blank.</summary>
public sealed record TidyWorkSynopsis(int WorkId, string Before, string Text) : ICommand;

public sealed class TidyWorkSynopsisHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<TidyWorkSynopsis>
{
    public const string Changed = "This work's synopsis has changed since the suggestion was made, so it was left alone.";

    public async Task HandleAsync(TidyWorkSynopsis command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var work = await db.Works.FirstOrDefaultAsync(w => w.Id == command.WorkId, ct)
            ?? throw new NotFoundException($"Work {command.WorkId} not found.");

        if (!SameText(work.Synopsis, command.Before))
            throw new DomainRuleException(Changed);

        work.TidySynopsis(command.Text);

        await db.SaveChangesAsync(ct);
    }

    private static string? Normalised(string? text) =>
        text?.Replace("\r\n", "\n").Replace('\r', '\n').Trim() is { Length: > 0 } t ? t : null;

    private static bool SameText(string? stored, string? before) =>
        string.Equals(Normalised(stored), Normalised(before), StringComparison.Ordinal);
}
