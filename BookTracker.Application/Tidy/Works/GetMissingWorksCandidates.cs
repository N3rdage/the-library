using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Works;

/// <summary>The books the missing-works tidy-up looks at, by id ascending: a
/// book with two or more works, or whose title or first work's subtitle holds
/// one of <see cref="GetMissingWorksCandidatesHandler.CollectionWords"/>.</summary>
public sealed record GetMissingWorksCandidates : IQuery<IReadOnlyList<int>>;

public sealed class GetMissingWorksCandidatesHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetMissingWorksCandidates, IReadOnlyList<int>>
{
    /// <summary>Words that make a title read like a collection; matched
    /// case-insensitively anywhere in the title or subtitle.</summary>
    public static readonly IReadOnlyList<string> CollectionWords =
        ["stories", "tales", "collected", "collection", "anthology", "omnibus", "selected"];

    public async Task<IReadOnlyList<int>> HandleAsync(GetMissingWorksCandidates query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var ids = (await db.Books.AsNoTracking()
            .Where(b => b.BookWorks.Count >= 2)
            .Select(b => b.Id)
            .ToListAsync(ct)).ToHashSet();

        foreach (var word in CollectionWords)
        {
            ids.UnionWith(await db.Books.AsNoTracking()
                .Where(b => b.Title.Contains(word)
                    || b.BookWorks
                        .OrderBy(bw => bw.Order).ThenBy(bw => bw.WorkId)
                        .Select(bw => bw.Work.Subtitle)
                        .FirstOrDefault()!.Contains(word))
                .Select(b => b.Id)
                .ToListAsync(ct));
        }

        return ids.Order().ToList();
    }
}
