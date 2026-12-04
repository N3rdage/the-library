namespace BookTracker.Application.Genres;

// The ids of the genres a set of subject strings matches, parents included.
public sealed record MatchGenres(IReadOnlyList<string> Candidates) : IQuery<IReadOnlyList<int>>;

public sealed class MatchGenresHandler(IDispatcher dispatcher) : IQueryHandler<MatchGenres, IReadOnlyList<int>>
{
    public async Task<IReadOnlyList<int>> HandleAsync(MatchGenres query, CancellationToken ct = default)
    {
        if (query.Candidates.Count == 0) return [];
        return GenreMatcher.MatchIds(query.Candidates, await dispatcher.Query(new GetGenreOptions(), ct));
    }
}
