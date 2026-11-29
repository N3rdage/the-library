namespace BookTracker.Application.Tidy.Genres;

/// <summary>A genre as the tidy-up rules see it: its place in the taxonomy.</summary>
public sealed record TaxonomyGenre(int Id, string Name, int? ParentId);

/// <summary>The genre ids one work carries.</summary>
public sealed record WorkGenres(int WorkId, IReadOnlyList<int> GenreIds);

public enum BookGenreIssueKind
{
    /// <summary>No work of the book carries a genre.</summary>
    NoGenre,

    /// <summary>A work carries a genre together with one of its ancestors.</summary>
    AncestorAlongsideDescendant,

    /// <summary>A fiction genre on a non-fiction book, or the reverse.</summary>
    WrongCategory,
}

/// <summary>One thing the rules found; <see cref="WorkId"/> and
/// <see cref="GenreId"/> name where, when it is about one genre of one
/// work.</summary>
public sealed record BookGenreIssue(BookGenreIssueKind Kind, int? WorkId = null, int? GenreId = null);

/// <summary>
/// The tidy-up rules for a book's genres, pure functions over ids so they are
/// checked without a database or an AI call. A book the rules flag is examined
/// before the rest.
/// </summary>
public static class BookGenreRules
{
    // The genre list (in the database) records no fiction or non-fiction flag,
    // only the tree, so the split is made here by the name of a genre's top-level
    // ancestor. Poetry and Performing Arts (plays and screenplays) are in
    // neither set: either kind of book can carry them, so they never flag. A
    // genre whose root is in neither set (one added by hand) is likewise left
    // alone.
    private static readonly HashSet<string> NonFictionRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "Reference", "Art", "Religion & Spirituality", "History", "Biography", "Science",
        "Psychology & Self-help", "Travel Writing", "Politics & Current Affairs", "Media Studies",
    };

    private static readonly HashSet<string> FictionRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "Fantasy", "Romance", "Mystery", "Science Fiction", "Historical Fiction", "Horror", "Thriller",
        "Adventure", "Literary Fiction", "Coming-of-Age", "Satire", "Dystopian", "Utopian",
        "Magical Realism", "Biographical Fiction", "Western",
    };

    public static IReadOnlyDictionary<int, TaxonomyGenre> Index(IEnumerable<TaxonomyGenre> taxonomy) =>
        taxonomy.ToDictionary(g => g.Id);

    /// <summary>True for a genre in a non-fiction tree, false for one in a
    /// fiction tree, null when it is in neither or not in the taxonomy.</summary>
    public static bool? IsNonFiction(int genreId, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy)
    {
        var root = RootOf(genreId, taxonomy);
        if (root is null) return null;
        if (NonFictionRoots.Contains(root.Name)) return true;
        return FictionRoots.Contains(root.Name) ? false : null;
    }

    /// <summary>The genres of <paramref name="genreIds"/> that another of them
    /// descends from, which a work need not carry as well.</summary>
    public static IReadOnlyList<int> RedundantAncestors(
        IReadOnlyCollection<int> genreIds, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy)
    {
        var redundant = new HashSet<int>();
        foreach (var id in genreIds)
            foreach (var ancestor in AncestorsOf(id, taxonomy))
                if (genreIds.Contains(ancestor)) redundant.Add(ancestor);
        return redundant.Order().ToList();
    }

    public static IReadOnlyList<BookGenreIssue> Check(
        bool nonFiction, IReadOnlyList<WorkGenres> works, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy)
    {
        var issues = new List<BookGenreIssue>();
        if (works.All(w => w.GenreIds.Count == 0)) issues.Add(new(BookGenreIssueKind.NoGenre));

        foreach (var work in works)
        {
            foreach (var ancestor in RedundantAncestors(work.GenreIds, taxonomy))
                issues.Add(new(BookGenreIssueKind.AncestorAlongsideDescendant, work.WorkId, ancestor));

            foreach (var id in work.GenreIds.Order())
                if (IsNonFiction(id, taxonomy) is { } genreIsNonFiction && genreIsNonFiction != nonFiction)
                    issues.Add(new(BookGenreIssueKind.WrongCategory, work.WorkId, id));
        }
        return issues;
    }

    private static TaxonomyGenre? RootOf(int genreId, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy)
    {
        if (!taxonomy.TryGetValue(genreId, out var root)) return null;
        foreach (var ancestor in AncestorsOf(genreId, taxonomy)) root = taxonomy[ancestor];
        return root;
    }

    // Parent, grandparent and so on; stops at a cycle rather than looping.
    private static IEnumerable<int> AncestorsOf(int genreId, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy)
    {
        var seen = new HashSet<int> { genreId };
        var current = taxonomy.GetValueOrDefault(genreId);
        while (current?.ParentId is { } parentId && taxonomy.ContainsKey(parentId) && seen.Add(parentId))
        {
            yield return parentId;
            current = taxonomy[parentId];
        }
    }
}
