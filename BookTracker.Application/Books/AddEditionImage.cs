using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>Adds a photo at <paramref name="Url"/> to the end of an Edition's
/// images, optionally of one of its copies. The upload itself stays in the Web
/// layer; this handler owns only the persistence half. Returns the new image's
/// id. The edition's rules (at most twelve images, the copy belongs to it, the
/// caption's length) live on <see cref="Edition.AddImage"/>.</summary>
public sealed record AddEditionImage(int EditionId, EditionImageKind Kind, string Url, string? Caption, int? CopyId)
    : ICommand<int>;

public sealed class AddEditionImageHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<AddEditionImage, int>
{
    public async Task<int> HandleAsync(AddEditionImage command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var edition = await EditionImageLoading.LoadEditionAsync(db, command.EditionId, ct);

        var image = edition.AddImage(command.Kind, command.Url, command.Caption, command.CopyId, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        return image.Id;
    }
}
