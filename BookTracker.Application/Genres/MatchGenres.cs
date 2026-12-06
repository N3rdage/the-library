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

/// <summary>One lookup subject and the genres it fits on its own, parents included; no ids when it fits none.</summary>
public sealed record SubjectGenres(string Subject, IReadOnlyList<int> GenreIds);

// Each subject matched on its own, in subject order, so a screen can show which subject maps to which genres.
public sealed record MatchSubjectGenres(IReadOnlyList<string> Subjects) : IQuery<IReadOnlyList<SubjectGenres>>;

public sealed class MatchSubjectGenresHandler(IDispatcher dispatcher) : IQueryHandler<MatchSubjectGenres, IReadOnlyList<SubjectGenres>>
{
    public async Task<IReadOnlyList<SubjectGenres>> HandleAsync(MatchSubjectGenres query, CancellationToken ct = default)
    {
        if (query.Subjects.Count == 0) return [];
        var genres = await dispatcher.Query(new GetGenreOptions(), ct);
        return [.. query.Subjects.Select(s => new SubjectGenres(s, GenreMatcher.MatchIds([s], genres)))];
    }
}
