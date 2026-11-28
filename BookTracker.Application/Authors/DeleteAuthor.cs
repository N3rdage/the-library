using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Authors;

/// <summary>Deletes an author nothing refers to: credited on no work in any
/// role and not the canonical of any pen name. Otherwise refuses with a
/// user-facing message saying why. Dismissed-duplicate rows naming the author
/// go with it.</summary>
public sealed record DeleteAuthor(int AuthorId) : ICommand<AuthorAdminResult>;

public sealed class DeleteAuthorHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<DeleteAuthor, AuthorAdminResult>
{
    public async Task<AuthorAdminResult> HandleAsync(DeleteAuthor command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var author = await db.Authors.FirstOrDefaultAsync(a => a.Id == command.AuthorId, ct);
        if (author is null) return AuthorAdminResult.NoOp;

        var credits = await db.WorkAuthors
            .Where(wa => wa.AuthorId == command.AuthorId)
            .Select(wa => wa.WorkId)
            .Distinct()
            .CountAsync(ct);
        var penNames = await db.Authors.CountAsync(a => a.CanonicalAuthorId == command.AuthorId, ct);

        if (credits > 0 || penNames > 0)
        {
            var reasons = new List<string>();
            if (credits > 0)
            {
                reasons.Add($"is credited on {credits} work{(credits == 1 ? "" : "s")}");
            }
            if (penNames > 0)
            {
                reasons.Add($"has {penNames} pen name{(penNames == 1 ? "" : "s")} linked to it");
            }

            var unlink = penNames > 0 ? " Unlink them first." : "";
            return AuthorAdminResult.Error(
                $"\"{author.Name}\" {string.Join(" and ", reasons)}, so it can't be deleted.{unlink}");
        }

        var dismissals = await db.IgnoredDuplicates
            .Where(d => d.EntityType == DuplicateEntityType.Author
                && (d.LowerId == command.AuthorId || d.HigherId == command.AuthorId))
            .ToListAsync(ct);
        db.IgnoredDuplicates.RemoveRange(dismissals);
        db.Authors.Remove(author);
        await db.SaveChangesAsync(ct);
        return AuthorAdminResult.Ok($"Deleted \"{author.Name}\".");
    }
}
