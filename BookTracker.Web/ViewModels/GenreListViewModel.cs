using BookTracker.Application;
using BookTracker.Application.Genres;

namespace BookTracker.Web.ViewModels;

/// <summary>One line of the genre tree: the genre and how deep it sits (0 for top level).</summary>
public record GenreTreeRow(GenreListItem Genre, int Depth);

// Backs the /genres page. Reads the flat genre list through GetGenreList and
// arranges it as a tree (top-level genres by name, each followed by its
// sub-genres); writes dispatch AddGenre / RenameGenre / MergeGenre /
// DeleteGenre, whose rules live in the Application layer. A refused command
// carries its reason in the result and lands in Error; a success message goes to
// SuccessMessage and the list reloads.
public class GenreListViewModel(IDispatcher dispatcher) : DispatchingViewModel
{
    public bool Loading { get; private set; } = true;
    public IReadOnlyList<GenreListItem> Genres { get; private set; } = [];
    public IReadOnlyList<GenreTreeRow> Tree { get; private set; } = [];
    public string? SuccessMessage { get; set; }

    public async Task LoadAsync()
    {
        Loading = true;
        Genres = await dispatcher.Query(new GetGenreList());
        Tree = BuildTree(Genres);
        Loading = false;
    }

    public async Task AddAsync(string name, int? parentGenreId) =>
        await ApplyAsync(await DispatchAsync(() => dispatcher.Send(new AddGenre(name, parentGenreId))));

    public async Task RenameAsync(int genreId, string newName) =>
        await ApplyAsync(await DispatchAsync(() => dispatcher.Send(new RenameGenre(genreId, newName))));

    public async Task MergeAsync(int sourceId, int targetId) =>
        await ApplyAsync(await DispatchAsync(() => dispatcher.Send(new MergeGenre(sourceId, targetId))));

    public async Task DeleteAsync(int genreId) =>
        await ApplyAsync(await DispatchAsync(() => dispatcher.Send(new DeleteGenre(genreId))));

    /// <summary>The genres a merge of <paramref name="sourceId"/> may go into: every
    /// genre except the source and its descendants, narrowed by <paramref name="term"/>.</summary>
    public IEnumerable<GenreListItem> MergeTargets(int sourceId, string? term)
    {
        var excluded = DescendantIds(sourceId);
        excluded.Add(sourceId);
        var targets = Genres.Where(g => !excluded.Contains(g.Id));
        if (!string.IsNullOrWhiteSpace(term))
            targets = targets.Where(g => g.Name.Contains(term, StringComparison.OrdinalIgnoreCase));
        return targets.Take(20);
    }

    private async Task ApplyAsync(GenreAdminResult? result)
    {
        SuccessMessage = null;
        if (result is null) return;
        if (result.Success)
        {
            SuccessMessage = result.SuccessMessage;
            await LoadAsync();
        }
        else
        {
            Error = result.ErrorMessage;
        }
    }

    private HashSet<int> DescendantIds(int genreId)
    {
        var found = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(genreId);
        while (pending.Count > 0)
        {
            var parentId = pending.Pop();
            foreach (var child in Genres.Where(g => g.ParentGenreId == parentId))
            {
                if (found.Add(child.Id)) pending.Push(child.Id);
            }
        }
        return found;
    }

    private static List<GenreTreeRow> BuildTree(IReadOnlyList<GenreListItem> genres)
    {
        var childrenByParent = genres
            .Where(g => g.ParentGenreId is not null)
            .ToLookup(g => g.ParentGenreId!.Value);
        var rows = new List<GenreTreeRow>(genres.Count);

        void Add(GenreListItem genre, int depth)
        {
            rows.Add(new GenreTreeRow(genre, depth));
            foreach (var child in childrenByParent[genre.Id].OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
                Add(child, depth + 1);
        }

        foreach (var top in genres.Where(g => g.ParentGenreId is null).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
            Add(top, 0);
        return rows;
    }
}
