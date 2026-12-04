using System.Text.RegularExpressions;

namespace BookTracker.Application.Genres;

// Matches free-form upstream subject strings (Open Library subjects, a photo's
// reference-work hint) against the genre catalogue. The Blazor picker, the
// bulk-add rows and the Vue Add page's lookups all share it.
public static class GenreMatcher
{
    /// <summary>Match a free-form upstream subject string ("Detective and
    /// mystery stories, English") against one of our preset genre names
    /// ("Mystery"). The preset must appear inside the candidate as a
    /// contiguous, word-bounded phrase. Word-boundary regex protects
    /// against substring-only matches ("Science" → "Science Fiction" or
    /// "Romance" → "Romanticism").</summary>
    public static bool FuzzyGenreMatch(string candidate, string preset)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(preset)) return false;

        var c = candidate.Trim().ToLowerInvariant();
        var p = preset.Trim().ToLowerInvariant();

        if (c == p) return true;

        // \b matches a transition between word / non-word characters, so
        // multi-word presets ("Science Fiction") only fire when the whole
        // phrase appears in the candidate.
        return Regex.IsMatch(c, $@"\b{Regex.Escape(p)}\b");
    }

    /// <summary>The ids of the genres the candidates match, in candidate order,
    /// each candidate taking the first genre in <paramref name="genres"/> it
    /// fuzzy-matches and that genre's parent following it. Each id appears once.</summary>
    public static IReadOnlyList<int> MatchIds(IReadOnlyList<string> candidates, IReadOnlyList<GenrePickerOption> genres)
    {
        var ids = new List<int>();
        foreach (var candidate in candidates)
        {
            var match = genres.FirstOrDefault(g => FuzzyGenreMatch(candidate, g.Name));
            if (match is null) continue;
            if (!ids.Contains(match.Id)) ids.Add(match.Id);
            if (match.ParentGenreId is int parentId && !ids.Contains(parentId)) ids.Add(parentId);
        }
        return ids;
    }
}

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
