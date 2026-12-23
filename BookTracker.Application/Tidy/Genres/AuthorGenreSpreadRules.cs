namespace BookTracker.Application.Tidy.Genres;

/// <summary>One work of one author, as the author-wide sub-genre rule reads
/// it: the live book that holds it, the author it rolls up to (the canonical
/// author when the work's author is a pen name) and the genre ids it
/// carries.</summary>
public sealed record AuthorWorkRow(
    int BookId, string BookTitle, int BookWorkCount, int WorkId, string WorkTitle,
    int AuthorId, string AuthorName, IReadOnlyList<int> GenreIds);

/// <summary>A sub-genre found on every work of an author, on one of those
/// works. <see cref="WorkCount"/> is how many works the author has;
/// <see cref="WorkGenreIds"/> are all the genres the work carries now,
/// ascending.</summary>
public sealed record AuthorGenreSpreadFinding(
    int BookId, string BookTitle, int BookWorkCount, int WorkId, string WorkTitle,
    string AuthorName, int WorkCount, int GenreId, string GenreName, IReadOnlyList<int> WorkGenreIds);

/// <summary>
/// The rule for a sub-genre on every work of an author, a pure function over
/// the rows so it is checked without a database. An author with at least
/// <see cref="MinimumWorks"/> works, counted once each however many books hold
/// them, is checked; each sub-genre (a genre with a parent) that every one of
/// those works carries gives one finding per work. A top-level genre is never
/// found.
/// </summary>
public static class AuthorGenreSpreadRules
{
    public const int MinimumWorks = 3;

    public static IReadOnlyList<AuthorGenreSpreadFinding> Find(
        IEnumerable<AuthorWorkRow> rows, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy)
    {
        var findings = new List<AuthorGenreSpreadFinding>();
        foreach (var author in rows.GroupBy(r => r.AuthorId))
        {
            // A work held by several books is one work; its lowest-id book speaks for it.
            var works = author
                .GroupBy(r => r.WorkId)
                .Select(g => g.OrderBy(r => r.BookId).First())
                .OrderBy(r => r.BookId).ThenBy(r => r.WorkId)
                .ToList();
            if (works.Count < MinimumWorks) continue;

            var common = works
                .Select(w => w.GenreIds.ToHashSet())
                .Aggregate((all, next) => { all.IntersectWith(next); return all; });

            foreach (var genreId in common.Order())
            {
                if (!taxonomy.TryGetValue(genreId, out var genre) || genre.ParentId is null) continue;
                findings.AddRange(works.Select(w => new AuthorGenreSpreadFinding(
                    w.BookId, w.BookTitle, w.BookWorkCount, w.WorkId, w.WorkTitle,
                    w.AuthorName, works.Count, genreId, genre.Name, w.GenreIds.Distinct().Order().ToList())));
            }
        }
        return findings.OrderBy(f => f.BookId).ThenBy(f => f.WorkId).ThenBy(f => f.GenreId).ToList();
    }
}
