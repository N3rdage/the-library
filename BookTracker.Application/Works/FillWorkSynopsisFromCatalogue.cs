using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Works;

/// <summary>Gives a Work with no synopsis the text a catalogue returned, with
/// its provider, through <see cref="Work.FillSynopsisFromCatalogue"/>. Throws
/// <see cref="NotFoundException"/> when the Work is gone and
/// <see cref="DomainRuleException"/> when it already has a synopsis, of any
/// source, or the source is not a catalogue.</summary>
public sealed record FillWorkSynopsisFromCatalogue(int WorkId, string Text, SynopsisSource Source) : ICommand;

public sealed class FillWorkSynopsisFromCatalogueHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<FillWorkSynopsisFromCatalogue>
{
    public async Task HandleAsync(FillWorkSynopsisFromCatalogue command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var work = await db.Works.FirstOrDefaultAsync(w => w.Id == command.WorkId, ct)
            ?? throw new NotFoundException($"Work {command.WorkId} not found.");

        work.FillSynopsisFromCatalogue(command.Text, command.Source);

        await db.SaveChangesAsync(ct);
    }
}
