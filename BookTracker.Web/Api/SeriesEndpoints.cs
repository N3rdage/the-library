using System.Text.Json.Serialization;
using BookTracker.Application;
using BookTracker.Application.Formatting;
using BookTracker.Application.Series;
using BookTracker.Data.Models;

namespace BookTracker.Web.Api;

// Series list, detail and write endpoints for the Vue front end. A duplicate
// name (409) and an update of a missing series (404) come from the group's
// exception filter.
public static class SeriesEndpoints
{
    public static IEndpointRouteBuilder MapSeriesEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/series", ListAsync)
            .WithName("GetSeriesList")
            .Produces<IReadOnlyList<SeriesListItem>>()
            .ProducesValidationProblem();
        app.MapGet("/series/{seriesId:int}", GetAsync)
            .WithName("GetSeries")
            .Produces<SeriesDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapGet("/series/{seriesId:int}/page", PageAsync)
            .WithName("GetSeriesPage")
            .Produces<SeriesPage>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/series", CreateAsync)
            .Accepts<SaveSeriesRequest>("application/json")
            .WithName("CreateSeries")
            .Produces<CreateSeriesResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPut("/series/{seriesId:int}", UpdateAsync)
            .Accepts<SaveSeriesRequest>("application/json")
            .WithName("UpdateSeries")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapDelete("/series/{seriesId:int}", DeleteAsync)
            .WithName("DeleteSeries")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapGet("/series/{seriesId:int}/book-candidates", BookCandidatesAsync)
            .WithName("GetSeriesBookCandidates")
            .Produces<IReadOnlyList<SeriesBookSearchResult>>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapGet("/series/{seriesId:int}/placeholder", PlaceholderAsync)
            .WithName("FindPlaceholderVolume")
            .Produces<PlaceholderVolume>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem();
        app.MapPost("/series/{seriesId:int}/books/{bookId:int}", AddBookAsync)
            .WithName("AddBookToSeries")
            .Produces<SeriesBookRow>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapDelete("/series/{seriesId:int}/books/{bookId:int}", RemoveBookAsync)
            .WithName("RemoveBookFromSeries")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPut("/series/{seriesId:int}/books/{bookId:int}/order", SetBookOrderAsync)
            .Accepts<SetBookOrderRequest>("application/json")
            .WithName("SetSeriesBookOrder")
            .Produces<SetBookOrderResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    // `type` is optional; a number is refused like any other unknown name.
    internal static async Task<IResult> ListAsync(
        string? search, string? type, IDispatcher dispatcher, CancellationToken ct)
    {
        SeriesType? parsed = null;
        if (!string.IsNullOrWhiteSpace(type))
        {
            var name = type.Trim();
            if (!Enum.TryParse<SeriesType>(name, ignoreCase: true, out var value)
                || !Enum.IsDefined(value) || !char.IsLetter(name[0]))
                return ApiProblemDetails.Invalid("type", "Use Series or Collection.");
            parsed = value;
        }

        return Results.Ok(await dispatcher.Query(new GetSeriesList(search, parsed), ct));
    }

    internal static async Task<IResult> GetAsync(int seriesId, IDispatcher dispatcher, CancellationToken ct)
    {
        var detail = await dispatcher.Query(new GetSeriesDetail(seriesId), ct);
        return detail is null
            ? Results.Problem(
                statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "That series was not found.")
            : Results.Ok(detail);
    }

    // The reading page: the series' header facts and its books with covers.
    internal static async Task<IResult> PageAsync(int seriesId, IDispatcher dispatcher, CancellationToken ct)
    {
        var page = await dispatcher.Query(new GetSeriesPage(seriesId), ct);
        return page is null ? SeriesNotFound() : Results.Ok(page);
    }

    internal static async Task<IResult> CreateAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ReadValidAsync(context, ct);
        if (problem is not null) return problem;

        var id = await dispatcher.Send(
            new CreateSeries(request!.Name!, request.Author, request.Type, request.ExpectedCount, request.Description), ct);
        return TypedResults.Created($"/api/series/{id}", new CreateSeriesResponse(id));
    }

    internal static async Task<IResult> UpdateAsync(
        int seriesId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ReadValidAsync(context, ct);
        if (problem is not null) return problem;

        await dispatcher.Send(
            new UpdateSeries(seriesId, request!.Name!, request.Author, request.Type, request.ExpectedCount, request.Description), ct);
        return Results.NoContent();
    }

    // Deleting a series that is already gone is still a 204.
    internal static async Task<IResult> DeleteAsync(
        int seriesId, bool? deleteBooks, IDispatcher dispatcher, CancellationToken ct)
    {
        await dispatcher.Send(new DeleteSeries(seriesId, deleteBooks ?? false), ct);
        return Results.NoContent();
    }

    // A blank q is an empty list; the series' current books are never offered.
    internal static async Task<IResult> BookCandidatesAsync(
        int seriesId, string? q, IDispatcher dispatcher, CancellationToken ct)
    {
        var series = await dispatcher.Query(new GetSeriesDetail(seriesId), ct);
        if (series is null) return SeriesNotFound();

        return Results.Ok(await dispatcher.Query(
            new SearchBooksForSeries(q ?? "", series.Books.Select(b => b.Id).ToList()), ct));
    }

    // The Add page asks once it knows a series and an order; no placeholder
    // there (or no such series) is a 204, as the series suggestion answers.
    internal static async Task<IResult> PlaceholderAsync(
        int seriesId, int? order, IDispatcher dispatcher, CancellationToken ct)
    {
        if (order is null or < 1)
            return ApiProblemDetails.Invalid("order", "Send a whole-number order from 1.");

        var found = await dispatcher.Query(new FindPlaceholderVolume(seriesId, order.Value), ct);
        return found is null ? Results.NoContent() : Results.Ok(found);
    }

    // The row carries the order the handler assigned (one past the series' last).
    internal static async Task<IResult> AddBookAsync(
        int seriesId, int bookId, IDispatcher dispatcher, CancellationToken ct)
    {
        if (await dispatcher.Query(new GetSeriesDetail(seriesId), ct) is null) return SeriesNotFound();
        if (await dispatcher.Query(new GetSeriesBookRow(bookId), ct) is null) return BookNotFound();

        await dispatcher.Send(new AddBookToSeries(seriesId, bookId), ct);
        var row = await dispatcher.Query(new GetSeriesBookRow(bookId), ct);
        return row is null ? BookNotFound() : Results.Ok(row);
    }

    // A book that is not in this series is already out of it, so that is a 204 too.
    internal static async Task<IResult> RemoveBookAsync(
        int seriesId, int bookId, IDispatcher dispatcher, CancellationToken ct)
    {
        var series = await dispatcher.Query(new GetSeriesDetail(seriesId), ct);
        if (series is null) return SeriesNotFound();

        if (series.Books.Any(b => b.Id == bookId))
            await dispatcher.Send(new RemoveBookFromSeries(bookId), ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> SetBookOrderAsync(
        int seriesId, int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<SetBookOrderRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        var (order, display) = SeriesOrderParser.Parse(request.Order);
        if (order is null && display is null && !string.IsNullOrWhiteSpace(request.Order))
            return ApiProblemDetails.Invalid("order", "Use a whole number from 1, or a label such as 4.5 or 1A.");

        var series = await dispatcher.Query(new GetSeriesDetail(seriesId), ct);
        if (series is null) return SeriesNotFound();
        if (!series.Books.Any(b => b.Id == bookId)) return BookNotFound();

        await dispatcher.Send(new SetBookSeriesOrder(bookId, order, display), ct);
        return Results.Ok(new SetBookOrderResponse(order, SeriesOrderParser.Format(order, display)));
    }

    private static IResult SeriesNotFound() => Results.Problem(
        statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "That series was not found.");

    private static IResult BookNotFound() => Results.Problem(
        statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "That book was not found.");

    // The aggregate trims name, author and description, so the limits apply to
    // the trimmed values: the column limits for name and author, the synopsis
    // limit for the description.
    private static async Task<(SaveSeriesRequest? Request, IResult? Problem)> ReadValidAsync(
        HttpContext context, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<SaveSeriesRequest>(context, ct);
        if (problem is not null) return (null, problem);
        if (request is null)
            return (null, ApiProblemDetails.Invalid("body", "A request body is required."));
        if (string.IsNullOrWhiteSpace(request.Name))
            return (null, ApiProblemDetails.Invalid("name", "A name is required."));
        if (!Enum.IsDefined(request.Type))
            return (null, ApiProblemDetails.Invalid("type", "Use Series or Collection."));
        if (request.ExpectedCount is < 1)
            return (null, ApiProblemDetails.Invalid("expectedCount", "The expected count must be 1 or more."));
        if (ApiProblemDetails.FirstTooLong(
                ("name", request.Name, 300),
                ("author", request.Author, 200),
                ("description", request.Description, SynopsisRules.MaxLength)) is { } tooLong)
            return (null, tooLong);
        return (request, null);
    }
}

public sealed record SaveSeriesRequest(
    string? Name,
    string? Author,
    [property: JsonRequired] SeriesType Type,
    int? ExpectedCount,
    string? Description);

public sealed record CreateSeriesResponse(int Id);

public sealed record SetBookOrderRequest([property: JsonRequired] string Order);

public sealed record SetBookOrderResponse(int? Order, string? Display);
