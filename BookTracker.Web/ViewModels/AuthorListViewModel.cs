using BookTracker.Application;
using BookTracker.Application.Authors;

namespace BookTracker.Web.ViewModels;

// Backs /authors as a compact searchable list. Per-row counts (works,
// books, series) are rolled up onto canonical rows — Stephen King's
// counts include Bachman titles when Bachman is marked as an alias.
// Alias rows show their own counts only.
//
// Detail / rename / alias-management lives at /authors/{id} via
// AuthorDetailViewModel — this VM only renders the listing.
public class AuthorListViewModel(IDispatcher dispatcher) : DispatchingViewModel
{
    public bool Loading { get; private set; } = true;
    public IReadOnlyList<AuthorRow> Authors { get; private set; } = [];

    /// <summary>Free-text filter; matches the row name OR any of its alias names so that
    /// typing a pen name surfaces the canonical row even when the alias row is hidden.</summary>
    public string SearchTerm { get; set; } = "";

    /// <summary>When false, only canonical authors render. Defaults to true (show every row).</summary>
    public bool ShowAliases { get; set; } = true;

    /// <summary>When true, only authors nothing refers to (no credits, no pen names) render.</summary>
    public bool UnusedOnly { get; set; }

    /// <summary>Text for the page to show after a delete succeeded; null otherwise.</summary>
    public string? SuccessMessage { get; private set; }

    /// <summary>Filter applied to <see cref="Authors"/> using <see cref="SearchTerm"/>,
    /// <see cref="ShowAliases"/> and <see cref="UnusedOnly"/>.</summary>
    public IEnumerable<AuthorRow> FilteredAuthors
    {
        get
        {
            IEnumerable<AuthorRow> q = Authors;

            if (UnusedOnly)
            {
                q = q.Where(a => a.IsUnused);
            }

            if (!ShowAliases)
            {
                q = q.Where(a => a.CanonicalAuthorId is null);
            }

            if (!string.IsNullOrWhiteSpace(SearchTerm))
            {
                var term = SearchTerm.Trim();
                q = q.Where(a =>
                    a.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    a.AliasNames.Any(n => n.Contains(term, StringComparison.OrdinalIgnoreCase)));
            }

            return q;
        }
    }

    public async Task LoadAsync()
    {
        Loading = true;
        Authors = await dispatcher.Query(new GetAuthorList());
        Loading = false;
    }

    public async Task DeleteAsync(int id)
    {
        SuccessMessage = null;
        var result = await DispatchAsync(() => dispatcher.Send(new DeleteAuthor(id)));
        if (result?.ErrorMessage is { } message) Error = message;
        SuccessMessage = result?.SuccessMessage;
        await LoadAsync();
    }

    /// <summary>Deletes every unused row currently shown (so the search term and
    /// alias toggle apply), then reloads once. Refusals are joined into
    /// <see cref="Error"/>; the count of deleted authors goes into <see cref="SuccessMessage"/>.</summary>
    public async Task DeleteAllShownAsync()
    {
        SuccessMessage = null;
        Error = null;
        var targets = FilteredAuthors.Where(a => a.IsUnused).Select(a => a.Id).ToList();
        var errors = new List<string>();
        var deleted = 0;
        foreach (var id in targets)
        {
            var result = await DispatchAsync(() => dispatcher.Send(new DeleteAuthor(id)));
            if (result is { Success: true }) deleted++;
            else if (result?.ErrorMessage is { } message) errors.Add(message);
            else if (Error is { } refused) errors.Add(refused);
        }

        SuccessMessage = deleted == 0 ? null : $"Deleted {deleted} unused author{(deleted == 1 ? "" : "s")}.";
        Error = errors.Count == 0 ? null : string.Join(" ", errors);
        await LoadAsync();
    }
}
