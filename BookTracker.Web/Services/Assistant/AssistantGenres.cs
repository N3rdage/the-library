using BookTracker.Application.Genres;
using BookTracker.Application.Tidy.Genres;

namespace BookTracker.Web.Services.Assistant;

/// <summary>What became of a proposed list of genre names: the library's own names
/// kept (in the order given, each once), the names not in the library's genre list,
/// and the genres left out because a sub-genre of theirs is proposed too.</summary>
internal sealed record GenreResolution(
    IReadOnlyList<string> Kept, IReadOnlyList<string> Unknown, IReadOnlyList<string> ImpliedByChild)
{
    /// <summary>The kept names as the form field's value, separated by "; ".</summary>
    public string Value => string.Join("; ", Kept);
}

internal static class AssistantGenres
{
    private const char Separator = ';';

    /// <summary>Matches each name (ignoring case) against the library's genre list; a
    /// name that is not there is dropped, and so is a genre whose sub-genre is also
    /// proposed (the ancestor rule the genre tidy-up uses).</summary>
    public static GenreResolution Resolve(string value, IReadOnlyList<GenrePickerOption> library)
    {
        var byName = library.GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var matched = new List<GenrePickerOption>();
        var unknown = new List<string>();
        foreach (var name in value.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!byName.TryGetValue(name, out var genre)) unknown.Add(name);
            else if (matched.All(m => m.Id != genre.Id)) matched.Add(genre);
        }

        var taxonomy = BookGenreRules.Index(library.Select(g => new TaxonomyGenre(g.Id, g.Name, g.ParentGenreId)));
        var redundant = BookGenreRules.RedundantAncestors(matched.Select(g => g.Id).ToList(), taxonomy).ToHashSet();
        return new GenreResolution(
            matched.Where(g => !redundant.Contains(g.Id)).Select(g => g.Name).ToList(),
            unknown,
            matched.Where(g => redundant.Contains(g.Id)).Select(g => g.Name).ToList());
    }
}
