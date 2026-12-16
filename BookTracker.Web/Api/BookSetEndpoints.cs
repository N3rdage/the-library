using System.Text.Json.Serialization;
using BookTracker.Application;
using BookTracker.Application.Series;
using BookTracker.Application.Works;
using BookTracker.Data.Models;
using BookTracker.Web.Services.Covers;
using BookTracker.Web.Validation;

namespace BookTracker.Web.Api;

// A numbered set of books (volumes 1-22) added in one save. The preview reads
// what the add would do. Both refuse unreadable range text, a new series name
// that is taken and contributors the set cannot use as a 409 carrying the
// command's text, and a series id that is gone as a 404 (the group's filter).
public static class BookSetEndpoints
{
    public static IEndpointRouteBuilder MapBookSetEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/book-sets/preview", PreviewAsync)
            .Accepts<PreviewBookSetRequest>("application/json")
            .WithName("PreviewBookSet")
            .Produces<BookSetPreview>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/book-sets", AddAsync)
            .Accepts<AddBookSetRequest>("application/json")
            .WithName("AddBookSet")
            .Produces<AddBookSetResult>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    internal static async Task<IResult> PreviewAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<PreviewBookSetRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (SeriesProblem(request.SeriesId, request.SeriesName) is { } bad) return bad;

        return Results.Ok(await dispatcher.Query(
            new PreviewBookSet(request.SeriesId, request.SeriesName, request.Range ?? ""), ct));
    }

    internal static async Task<IResult> AddAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AddBookSetRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (SeriesProblem(request.SeriesId, request.SeriesName) is { } bad) return bad;
        if (!Enum.IsDefined(request.SeriesType))
            return ApiProblemDetails.Invalid("seriesType", "Use Series or Collection.");
        if (!Enum.IsDefined(request.Format))
            return ApiProblemDetails.Invalid("format", "That format is not recognised.");
        if (!Enum.IsDefined(request.Condition))
            return ApiProblemDetails.Invalid("condition", "That condition is not recognised.");
        if (!Enum.IsDefined(request.Category))
            return ApiProblemDetails.Invalid("category", "Use Fiction or NonFiction.");
        if (request.ExpectedCount is < 1)
            return ApiProblemDetails.Invalid("expectedCount", "The expected count must be 1 or more.");
        if (request.Contributors is null || request.Contributors.Any(c => c is null || !Enum.IsDefined(c.Role)))
            return ApiProblemDetails.Invalid("contributors", "Each contributor needs a name and a known role.");
        if (ApiProblemDetails.FirstTooLong(
                ("seriesName", request.SeriesName, 300),
                ("publisherName", request.PublisherName, Publisher.NameMaxLength),
                ("coverUrl", request.CoverUrl, Book.CoverUrlMaxLength)) is { } tooLong)
            return tooLong;
        if (!CoverFetchPolicy.IsAcceptableCoverUrl(request.CoverUrl))
            return ApiProblemDetails.Invalid("coverUrl", CoverUrlAttribute.Message);

        var result = await dispatcher.Send(new AddBookSet(
            request.SeriesId,
            request.SeriesName,
            request.SeriesType,
            request.ExpectedCount,
            request.Contributors,
            request.PublisherName,
            request.Format,
            request.Condition,
            request.CoverUrl,
            request.Category,
            request.Range ?? ""), ct);
        return TypedResults.Created($"/api/series/{result.SeriesId}", result);
    }

    private static IResult? SeriesProblem(int? seriesId, string? seriesName) =>
        (seriesId is null) == string.IsNullOrWhiteSpace(seriesName)
            ? ApiProblemDetails.Invalid("seriesId", "Send either an existing series or a new series name, not both and not neither.")
            : null;
}

public sealed record PreviewBookSetRequest(int? SeriesId, string? SeriesName, string? Range);

public sealed record AddBookSetRequest(
    int? SeriesId,
    string? SeriesName,
    [property: JsonRequired] SeriesType SeriesType,
    int? ExpectedCount,
    IReadOnlyList<ContributorInput>? Contributors,
    string? PublisherName,
    [property: JsonRequired] BookFormat Format,
    [property: JsonRequired] BookCondition Condition,
    string? CoverUrl,
    [property: JsonRequired] BookCategory Category,
    string? Range);
