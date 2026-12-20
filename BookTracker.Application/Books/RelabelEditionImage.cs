using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>Sets what one of an Edition's images shows: its kind, caption and
/// the copy it is of (null for the edition in general), in one save.</summary>
public sealed record RelabelEditionImage(int EditionId, int ImageId, EditionImageKind Kind, string? Caption, int? CopyId)
    : ICommand;

public sealed class RelabelEditionImageHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<RelabelEditionImage>
{
    public async Task HandleAsync(RelabelEditionImage command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var edition = await EditionImageLoading.LoadEditionAsync(db, command.EditionId, ct);
        EditionImageLoading.EnsureImage(edition, command.ImageId);

        edition.RelabelImage(command.ImageId, command.Kind, command.Caption, command.CopyId);
        await db.SaveChangesAsync(ct);
    }
}
