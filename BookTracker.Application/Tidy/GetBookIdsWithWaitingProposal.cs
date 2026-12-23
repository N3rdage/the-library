using BookTracker.Application.Tidy.Genres;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>The ids of the books that have a waiting proposal of one kind,
/// read from the proposals' subject keys, so a strategy can leave a book alone
/// while another kind's suggestion for it waits. Only <c>BookGenres</c> and
/// <c>AuthorGenreSpread</c> are read; any other kind gives none.</summary>
public sealed record GetBookIdsWithWaitingProposal(TidyProposalKind Kind) : IQuery<IReadOnlySet<int>>;

public sealed class GetBookIdsWithWaitingProposalHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetBookIdsWithWaitingProposal, IReadOnlySet<int>>
{
    public async Task<IReadOnlySet<int>> HandleAsync(GetBookIdsWithWaitingProposal query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var keys = await db.TidyProposals.AsNoTracking()
            .Where(p => p.Kind == query.Kind && p.State == TidyProposalState.Waiting)
            .Select(p => p.SubjectKey)
            .ToListAsync(ct);

        var ids = new HashSet<int>();
        foreach (var key in keys)
        {
            var ok = false;
            var bookId = 0;
            switch (query.Kind)
            {
                case TidyProposalKind.BookGenres:
                    ok = BookGenresSubject.TryParseBookId(key, out bookId);
                    break;
                case TidyProposalKind.AuthorGenreSpread:
                    ok = AuthorGenreSpreadSubject.TryParseBookId(key, out bookId);
                    break;
            }
            if (ok) ids.Add(bookId);
        }
        return ids;
    }
}
