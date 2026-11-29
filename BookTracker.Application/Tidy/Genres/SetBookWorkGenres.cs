using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Genres;

/// <summary>Sets the genres of some of a book's works, each to exactly the ids
/// given, in one save. Throws <see cref="NotFoundException"/> when the book, a
/// work or a genre is gone, and <see cref="DomainRuleException"/> when a work
/// is not one of the book's; nothing is changed then. Setting the genres a
/// work already has changes nothing.</summary>
public sealed record SetBookWorkGenres(int BookId, IReadOnlyList<BookGenresWorkPayload> Works) : ICommand;

public sealed class SetBookWorkGenresHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<SetBookWorkGenres>
{
    public async Task HandleAsync(SetBookWorkGenres command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var book = await db.Books
            .Include(b => b.Works).ThenInclude(w => w.Genres)
            .FirstOrDefaultAsync(b => b.Id == command.BookId, ct)
            ?? throw new NotFoundException($"Book {command.BookId} not found.");

        var wantedIds = command.Works.SelectMany(w => w.GenreIds).Distinct().ToList();
        var genres = await db.Genres.Where(g => wantedIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, ct);
        var missing = wantedIds.Where(id => !genres.ContainsKey(id)).Order().ToList();
        if (missing.Count > 0)
            throw new NotFoundException($"Genre {missing[0]} not found.");

        foreach (var change in command.Works)
        {
            var work = book.Works.FirstOrDefault(w => w.Id == change.WorkId);
            if (work is null)
            {
                var exists = await db.Works.AnyAsync(w => w.Id == change.WorkId, ct);
                throw exists
                    ? new DomainRuleException($"Work {change.WorkId} is no longer in this book.")
                    : new NotFoundException($"Work {change.WorkId} not found.");
            }

            var ids = change.GenreIds.Distinct().ToHashSet();
            if (work.Genres.Select(g => g.Id).ToHashSet().SetEquals(ids)) continue;
            work.SetGenres(ids.Order().Select(id => genres[id]).ToList());
        }

        await db.SaveChangesAsync(ct);
    }
}
