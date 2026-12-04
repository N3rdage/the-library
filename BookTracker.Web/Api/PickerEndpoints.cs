using BookTracker.Application;
using BookTracker.Application.Genres;
using BookTracker.Application.Publishers;
using BookTracker.Application.Series;
using BookTracker.Application.Works;

namespace BookTracker.Web.Api;

// The Add page's picker reference data for the Vue front end: the series
// dropdown, the existing-Work typeahead, the genre picker and the publisher
// suggestions.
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
        app.MapGet("/publishers/options", GetPublisherOptionsAsync)
            .WithName("GetPublisherOptions")
            .Produces<IReadOnlyList<PublisherOption>>();
        return app;
    }

    internal const int MaxWorkResults = 20;

    internal static async Task<IResult> GetSeriesOptionsAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetSeriesOptions(), ct));

    // SearchWorks itself returns nothing for a query under two characters, as the
    // Add page's typeahead does, so only a blank query is refused here. A bookId
    // leaves out the works already on that book, as the Add work dialog needs.
    internal static async Task<IResult> SearchWorksAsync(string? q, int? bookId, IDispatcher dispatcher, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(q))
            return ApiProblemDetails.Invalid("q", "Enter some of a work's title to search.");

        return Results.Ok(await dispatcher.Query(new SearchWorks(q, ExcludeBookId: bookId, Max: MaxWorkResults), ct));
    }

    internal static async Task<IResult> GetGenreOptionsAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetGenreOptions(), ct));

    internal static async Task<IResult> GetPublisherOptionsAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetPublisherOptions(), ct));
}
