using System.Text.Json.Serialization;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Formatting;
using BookTracker.Data.Models;
using BookTracker.Web.Services.Covers;
using BookTracker.Web.Validation;
using Microsoft.AspNetCore.Mvc;

namespace BookTracker.Web.Api;

// The Add edition and Edit edition dialog's read and saves for the Vue front
// end: what EditionFormDialogViewModel's initialise and SaveAsync do.
public static class EditionEndpoints
{
    private const string DateMessage = "Couldn't read that date. Try 1987, 1987-10 or 1987-10-12.";

    public static IEndpointRouteBuilder MapEditionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/editions/{editionId:int}/edit-form", GetEditFormAsync)
            .WithName("GetEditionEditForm")
            .Produces<EditionEditFormResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/books/{bookId:int}/editions", AddEditionAsync)
            .Accepts<AddEditionRequest>("application/json")
            .WithName("AddEdition")
            .Produces<AddEditionResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPut("/editions/{editionId:int}", UpdateEditionAsync)
            .Accepts<UpdateEditionRequest>("application/json")
            .WithName("UpdateEdition")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/editions/{editionId:int}/cover", UploadCoverAsync)
            // Form binding adds antiforgery metadata, which the Vue client has no
            // token for; the /api group's X-Requested-With and Sec-Fetch-Site
            // filter (ApiGroup) is the cross-site defence (ADR section 4).
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(BookEndpoints.MaxCoverRequestBytes))
            .Accepts<UploadCoverForm>("multipart/form-data")
            .WithName("UploadEditionCover")
            .Produces<UploadCoverResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return app;
    }

    // The photo becomes this edition's own cover, marked as the user's; the
    // book's cover is left alone, as the Blazor edition upload dialog does.
    internal static async Task<IResult> UploadCoverAsync(
        int editionId,
        HttpRequest request,
        [FromServices] CoverPhotoUploader uploader,
        IDispatcher dispatcher,
        CancellationToken ct)
    {
        var (form, formProblem) = await ApiProblemDetails.ReadFormAsync(request, ct);
        if (formProblem is not null) return formProblem;
        var (file, problem) = BookEndpoints.CheckCoverPhoto(form!.Files.GetFiles("cover"), uploader);
        if (problem is not null) return problem;

        if (await dispatcher.Query(new GetEditionForEdit(editionId), ct) is null) return NotFound();

        var (url, failure) = await BookEndpoints.StoreCoverPhotoAsync(file!, uploader, editionId, ct);
        if (failure is not null) return failure;

        await dispatcher.Send(new SetEditionCover(editionId, url!, IsUserSupplied: true), ct);
        return Results.Ok(new UploadCoverResponse(url!));
    }

    // The print date comes as the text the save parses.
    internal static async Task<IResult> GetEditFormAsync(int editionId, IDispatcher dispatcher, CancellationToken ct)
    {
        var edition = await dispatcher.Query(new GetEditionForEdit(editionId), ct);
        return edition is null
            ? NotFound()
            : Results.Ok(new EditionEditFormResponse(
                edition.Id,
                edition.BookId,
                edition.Isbn,
                edition.Format,
                edition.PublisherName,
                PartialDateParser.Format(edition.DatePrinted, edition.DatePrintedPrecision),
                edition.CoverUrl));
    }

    // The Blazor dialog reads unparseable date text as no date; here it is a
    // validation problem. A missing book is the filter's 404.
    internal static async Task<IResult> AddEditionAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AddEditionRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (!Enum.IsDefined(request.Format))
            return ApiProblemDetails.Invalid("format", "That is not a format.");
        if (!Enum.IsDefined(request.FirstCopyCondition))
            return ApiProblemDetails.Invalid("firstCopyCondition", "That is not a condition.");
        if (PublisherOrCoverTooLong(request.Publisher, request.CoverUrl) is { } tooLong)
            return tooLong;
        if (!CoverFetchPolicy.IsAcceptableCoverUrl(request.CoverUrl))
            return ApiProblemDetails.Invalid("coverUrl", CoverUrlAttribute.Message);
        var datePrinted = PartialDateParser.TryParse(request.DatePrinted);
        if (datePrinted is null)
            return ApiProblemDetails.Invalid("datePrinted", DateMessage);

        var editionId = await dispatcher.Send(new AddEditionToBook(
            bookId,
            request.Isbn,
            request.Format,
            datePrinted.Date,
            datePrinted.Precision,
            request.Publisher,
            CoverOrNull(request.CoverUrl),
            request.FirstCopyCondition), ct);
        return TypedResults.Created((string?)null, new AddEditionResponse(editionId));
    }

    // The cover URL as stored stays saveable while unchanged; an edited one has
    // to be acceptable.
    internal static async Task<IResult> UpdateEditionAsync(
        int editionId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<UpdateEditionRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (!Enum.IsDefined(request.Format))
            return ApiProblemDetails.Invalid("format", "That is not a format.");
        var datePrinted = PartialDateParser.TryParse(request.DatePrinted);
        if (datePrinted is null)
            return ApiProblemDetails.Invalid("datePrinted", DateMessage);
        if (PublisherOrCoverTooLong(request.Publisher, request.CoverUrl) is { } tooLong)
            return tooLong;

        var stored = await dispatcher.Query(new GetEditionForEdit(editionId), ct);
        if (stored is null) return NotFound();
        var unchanged = string.Equals(request.CoverUrl?.Trim(), stored.CoverUrl?.Trim(), StringComparison.Ordinal);
        if (!unchanged && !CoverFetchPolicy.IsAcceptableCoverUrl(request.CoverUrl))
            return ApiProblemDetails.Invalid("coverUrl", CoverUrlAttribute.Message);

        await dispatcher.Send(new UpdateEdition(
            editionId,
            request.Isbn,
            request.Format,
            datePrinted.Date,
            datePrinted.Precision,
            request.Publisher,
            CoverOrNull(request.CoverUrl)), ct);
        return Results.NoContent();
    }

    private static IResult? PublisherOrCoverTooLong(string? publisher, string? coverUrl) =>
        ApiProblemDetails.FirstTooLong(
            ("publisher", publisher, Publisher.NameMaxLength),
            ("coverUrl", coverUrl, Book.CoverUrlMaxLength));

    private static string? CoverOrNull(string? url) => string.IsNullOrWhiteSpace(url) ? null : url.Trim();

    private static IResult NotFound() =>
        Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "That edition was not found.");
}

public sealed record EditionEditFormResponse(
    int Id,
    int BookId,
    string? Isbn,
    BookFormat Format,
    string? Publisher,
    string DatePrinted,
    string? CoverUrl);

/// <summary>The print date is free text ("1987", "Oct 1987", "1987-10-12"), parsed
/// here; blank is no date. The publisher is found or created by name.</summary>
public sealed record AddEditionRequest(
    string? Isbn,
    [property: JsonRequired] BookFormat Format,
    string? Publisher,
    string? DatePrinted,
    string? CoverUrl,
    [property: JsonRequired] BookCondition FirstCopyCondition);

public sealed record AddEditionResponse(int EditionId);

public sealed record UpdateEditionRequest(
    string? Isbn,
    [property: JsonRequired] BookFormat Format,
    string? Publisher,
    string? DatePrinted,
    string? CoverUrl);
