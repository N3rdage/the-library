using BookTracker.Application;
using BookTracker.Application.Genres;
using BookTracker.Application.Series;
using BookTracker.Application.Works;

namespace BookTracker.Web.Api;

// The Add page's picker reference data for the Vue front end: the series
// dropdown, the existing-Work typeahead and the genre picker.
public static class PickerEndpoints
{
    public static IEndpointRouteBuilder MapPickerEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/series/options", GetSeriesOptionsAsync)
            .WithName("GetSeriesOptions")
            .Produces<IReadOnlyList<SeriesPickerOption>>();
        app.MapGet("/works/search", SearchWorksAsync)
            .WithName("SearchWorks")
            .Produces<IReadOnlyList<WorkSearchResult>>()
            .ProducesValidationProblem();
        app.MapGet("/genres/options", GetGenreOptionsAsync)
            .WithName("GetGenreOptions")
            .Produces<IReadOnlyList<GenrePickerOption>>();
        return app;
    }

    internal const int MaxWorkResults = 20;

    internal static async Task<IResult> GetSeriesOptionsAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetSeriesOptions(), ct));

    // SearchWorks itself returns nothing for a query under two characters, as the
    // Add page's typeahead does, so only a blank query is refused here.
    internal static async Task<IResult> SearchWorksAsync(string? q, IDispatcher dispatcher, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(q))
            return ApiProblemDetails.Invalid("q", "Enter some of a work's title to search.");

        return Results.Ok(await dispatcher.Query(new SearchWorks(q, ExcludeBookId: null, Max: MaxWorkResults), ct));
    }

    internal static async Task<IResult> GetGenreOptionsAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetGenreOptions(), ct));
}
