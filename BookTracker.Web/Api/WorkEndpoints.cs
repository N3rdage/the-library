using BookTracker.Application;
using BookTracker.Application.Formatting;
using BookTracker.Application.Works;
using BookTracker.Data.Models;

namespace BookTracker.Web.Api;

// The Edit work dialog's read and save for the Vue front end: what
// WorkEditDialogViewModel's InitializeAsync and SaveAsync do.
public static class WorkEndpoints
{
    public static IEndpointRouteBuilder MapWorkEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/works/{workId:int}/edit-form", GetEditFormAsync)
            .WithName("GetWorkEditForm")
            .Produces<WorkEditFormResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPut("/works/{workId:int}", UpdateWorkAsync)
            .Accepts<UpdateWorkRequest>("application/json")
            .WithName("UpdateWork")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    // The first-published date comes as the text the save parses.
    internal static async Task<IResult> GetEditFormAsync(int workId, IDispatcher dispatcher, CancellationToken ct)
    {
        var work = await dispatcher.Query(new GetWorkForEdit(workId), ct);
        return work is null
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "That work was not found.")
            : Results.Ok(new WorkEditFormResponse(
                work.Id,
                work.Title,
                work.Subtitle,
                work.AuthorNames,
                work.Contributors.Select(c => new ContributorInput(c.Name, c.Role)).ToList(),
                PartialDateParser.Format(work.FirstPublishedDate, work.FirstPublishedDatePrecision),
                work.GenreIds,
                work.Synopsis));
    }

    // The Blazor dialog reads unparseable date text as no date; here it is a
    // validation problem. A work with no author and no other contributor is the
    // domain's refusal (409), where the Blazor dialog drops the save silently.
    internal static async Task<IResult> UpdateWorkAsync(
        int workId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<UpdateWorkRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (string.IsNullOrWhiteSpace(request.Title))
            return ApiProblemDetails.Invalid("title", "Title is required.");
        if (ApiProblemDetails.TooLong("title", request.Title, Book.TitleMaxLength) is { } tooLong)
            return tooLong;

        var contributors = (request.Contributors ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c.Name))
            .ToList();
        if (contributors.Any(c => !Enum.IsDefined(c.Role)))
            return ApiProblemDetails.Invalid("contributors", "That is not a contributor role.");
        if (contributors.Any(c => c.Role == AuthorRole.Author))
            return ApiProblemDetails.Invalid("contributors", "Authors go in the authors list, not the other contributors.");

        var firstPublished = PartialDateParser.TryParse(request.FirstPublished);
        if (firstPublished is null)
            return ApiProblemDetails.Invalid("firstPublished", "Couldn't read that date. Try 1973, 1973-10 or 1973-10-12.");

        await dispatcher.Send(new UpdateWork(
            workId,
            request.Title,
            request.Subtitle,
            request.Authors ?? [],
            contributors,
            firstPublished.Date,
            firstPublished.Precision,
            request.GenreIds ?? [],
            request.Synopsis), ct);
        return Results.NoContent();
    }
}

public sealed record WorkEditFormResponse(
    int Id,
    string Title,
    string? Subtitle,
    IReadOnlyList<string> Authors,
    IReadOnlyList<ContributorInput> Contributors,
    string FirstPublished,
    IReadOnlyList<int> GenreIds,
    string? Synopsis);

/// <summary>The first-published date is free text ("1973", "Oct 1973", "1973-10-12"),
/// parsed here; blank is no date.</summary>
public sealed record UpdateWorkRequest(
    string? Title,
    string? Subtitle,
    IReadOnlyList<string>? Authors,
    IReadOnlyList<ContributorInput>? Contributors,
    string? FirstPublished,
    IReadOnlyList<int>? GenreIds,
    string? Synopsis);
