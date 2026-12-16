using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data.Models;

namespace BookTracker.Web.Api;

// The Library list page's reads for the Vue front end. The filter parameters
// carry the same names and meanings as the Blazor /books URL, so the Vue page
// can pass its own URL straight through.
public static class LibraryEndpoints
{
    public static IEndpointRouteBuilder MapLibraryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/library/books", GetLibraryBooksAsync)
            .WithName("GetLibraryBooks")
            .Produces<LibraryBooksResult>()
            .ProducesValidationProblem();
        app.MapGet("/library/groups", GetLibraryGroupsAsync)
            .WithName("GetLibraryGroups")
            .Produces<IReadOnlyList<GroupRow>>()
            .ProducesValidationProblem();
        app.MapGet("/library/filter-options", GetLibraryFilterOptionsAsync)
            .WithName("GetLibraryFilterOptions")
            .Produces<LibraryFilterOptions>();
        return app;
    }

    // The handler clamps a page past the end, so only a missing or non-positive
    // page is normalised here.
    internal static async Task<IResult> GetLibraryBooksAsync(
        string? q, string? category, int? genre, int? tag, int? series, string? status,
        string? author, bool? removed, bool? various, int? page,
        IDispatcher dispatcher, CancellationToken ct)
    {
        var (filter, error) = BuildFilter(q, category, genre, tag, series, status, author, removed, various);
        if (error is not null)
            return error;

        return Results.Ok(await dispatcher.Query(new GetLibraryBooks(filter!, page is > 0 ? page.Value : 1), ct));
    }

    internal static async Task<IResult> GetLibraryGroupsAsync(
        string? q, string? category, int? genre, int? tag, int? series, string? status,
        string? author, bool? removed, bool? various, string? group,
        IDispatcher dispatcher, CancellationToken ct)
    {
        var groupBy = LibraryGroupBy.Author;
        if (!string.IsNullOrWhiteSpace(group))
        {
            if (!TryParseName(group, out groupBy))
                return ApiProblemDetails.Invalid("group", "Use Author or Genre.");
            if (groupBy == LibraryGroupBy.None)
                return ApiProblemDetails.Invalid("group", "The flat list is /api/library/books.");
        }

        var (filter, error) = BuildFilter(q, category, genre, tag, series, status, author, removed, various);
        if (error is not null)
            return error;

        return Results.Ok(await dispatcher.Query(new GetLibraryGroups(filter!, groupBy), ct));
    }

    internal static async Task<IResult> GetLibraryFilterOptionsAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetLibraryFilterOptions(), ct));

    private static (LibraryFilter? Filter, IResult? Error) BuildFilter(
        string? q, string? category, int? genre, int? tag, int? series, string? status,
        string? author, bool? removed, bool? various)
    {
        // Genre and series share the sentinel: 0 is all, -1 is the "(no ...)" bucket.
        if (genre is < -1)
            return (null, ApiProblemDetails.Invalid("genre", "Use 0 for all, -1 for no genre, or a genre id."));
        if (series is < -1)
            return (null, ApiProblemDetails.Invalid("series", "Use 0 for all, -1 for no series, or a series id."));
        if (tag is < 0)
            return (null, ApiProblemDetails.Invalid("tag", "Use 0 for all or a tag id."));

        BookStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseName<BookStatus>(status, out var s))
                return (null, ApiProblemDetails.Invalid("status", "Use a book status name such as Unread or Reading."));
            parsedStatus = s;
        }

        return (new LibraryFilter(
            NullIfBlank(q), NullIfBlank(category), genre ?? 0, tag ?? 0, series ?? 0,
            NullIfBlank(author), parsedStatus, removed == true, various == true), null);
    }

    // Enum.TryParse accepts numeric strings, so only a defined name that does not
    // start like a number is accepted.
    private static bool TryParseName<T>(string value, out T result) where T : struct, Enum
    {
        var name = value.Trim();
        return Enum.TryParse(name, ignoreCase: true, out result)
            && Enum.IsDefined(result)
            && char.IsLetter(name[0]);
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
