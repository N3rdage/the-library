using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data.Models;
using BookTracker.Web.Services.Covers;
using Microsoft.AspNetCore.Mvc;

namespace BookTracker.Web.Api;

// An edition's photos (front, back, spine, an inscription) for the Vue front
// end: upload, remove, relabel and reorder, each a command on the Edition
// aggregate. The upload and the blob delete stay here, in the Web layer.
public static class EditionImageEndpoints
{
    private const long MaxRequestBytes = CoverPhotoUploader.MaxUploadBytes + 1024 * 1024;

    public static IEndpointRouteBuilder MapEditionImageEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/editions/{editionId:int}/images", UploadAsync)
            // Form binding adds antiforgery metadata, which the Vue client has no
            // token for; the /api group's X-Requested-With and Sec-Fetch-Site
            // filter (ApiGroup) is the cross-site defence (ADR section 4).
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
            .Accepts<UploadEditionImageForm>("multipart/form-data")
            .WithName("UploadEditionImage")
            .Produces<UploadEditionImageResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        app.MapDelete("/editions/{editionId:int}/images/{imageId:int}", RemoveAsync)
            .WithName("RemoveEditionImage")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/editions/{editionId:int}/images/{imageId:int}/cover", UseAsCoverAsync)
            .WithName("UseEditionImageAsCover")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPut("/editions/{editionId:int}/images/{imageId:int}", RelabelAsync)
            .Accepts<RelabelEditionImageRequest>("application/json")
            .WithName("RelabelEditionImage")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPut("/editions/{editionId:int}/image-order", ReorderAsync)
            .Accepts<ReorderEditionImagesRequest>("application/json")
            .WithName("ReorderEditionImages")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    // The blob is uploaded before the row is added, so a refused add (no such
    // edition, a full edition, a copy that is not its own) deletes it again.
    internal static async Task<IResult> UploadAsync(
        int editionId,
        HttpRequest request,
        [FromServices] CoverPhotoUploader uploader,
        [FromServices] IBookCoverStorage storage,
        IDispatcher dispatcher,
        CancellationToken ct)
    {
        if (!uploader.IsEnabled)
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Cover storage is not available",
                detail: "Cover storage is not configured.");

        var (form, formProblem) = await ApiProblemDetails.ReadFormAsync(request, ct);
        if (formProblem is not null) return formProblem;

        var files = form!.Files.GetFiles("image");
        if (files.Count != 1)
            return ApiProblemDetails.Invalid("image", "Send exactly one image.");
        var file = files[0];
        if (CoverImageProcessor.AllowedMediaType(file.ContentType) is null)
            return ApiProblemDetails.Invalid("image", "The image must be a JPEG, PNG, GIF or WebP file.");
        if (file.Length > CoverPhotoUploader.MaxUploadBytes)
            return ApiProblemDetails.Invalid("image", $"The image must be at most {CoverPhotoUploader.MaxUploadBytes / (1024 * 1024)} MiB.");

        if (!Enum.TryParse<EditionImageKind>(form["kind"], ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
            return ApiProblemDetails.Invalid("kind", "That is not a kind of image.");
        var caption = form["caption"].ToString() is { Length: > 0 } text ? text : null;
        if (ApiProblemDetails.TooLong("caption", caption, EditionImage.CaptionMaxLength) is { } tooLong)
            return tooLong;
        int? copyId = null;
        if (!string.IsNullOrWhiteSpace(form["copyId"]))
        {
            if (!int.TryParse(form["copyId"], out var parsed))
                return ApiProblemDetails.Invalid("copyId", "That is not a copy.");
            copyId = parsed;
        }

        if (await dispatcher.Query(new GetEditionForEdit(editionId), ct) is null)
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "That edition was not found.");

        byte[] bytes;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream((int)file.Length))
        {
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        var upload = await uploader.UploadImageAsync(bytes, file.ContentType, editionId, ct);
        if (upload.ImageRefused)
            return ApiProblemDetails.Invalid("image", upload.ErrorMessage!);
        if (!upload.Success)
            return Results.Problem(statusCode: StatusCodes.Status502BadGateway, title: "Image upload failed", detail: upload.ErrorMessage);

        int imageId;
        try
        {
            imageId = await dispatcher.Send(new AddEditionImage(editionId, kind, upload.NewUrl!, caption, copyId), ct);
        }
        catch
        {
            await storage.DeleteAsync(upload.NewUrl, CancellationToken.None);
            throw;
        }
        return TypedResults.Created((string?)null, new UploadEditionImageResponse(imageId, upload.NewUrl!));
    }

    // The row goes first; a blob that cannot be deleted is only logged. No
    // delete when the URL is still a cover (the command returns null).
    internal static async Task<IResult> RemoveAsync(
        int editionId,
        int imageId,
        [FromServices] IBookCoverStorage storage,
        IDispatcher dispatcher,
        CancellationToken ct)
    {
        var url = await dispatcher.Send(new RemoveEditionImage(editionId, imageId), ct);
        if (url is not null)
            await storage.DeleteAsync(url, CancellationToken.None);
        return Results.NoContent();
    }

    internal static async Task<IResult> UseAsCoverAsync(
        int editionId, int imageId, IDispatcher dispatcher, CancellationToken ct)
    {
        await dispatcher.Send(new UseEditionImageAsCover(editionId, imageId), ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> RelabelAsync(
        int editionId, int imageId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<RelabelEditionImageRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (!Enum.IsDefined(request.Kind))
            return ApiProblemDetails.Invalid("kind", "That is not a kind of image.");
        if (ApiProblemDetails.TooLong("caption", request.Caption, EditionImage.CaptionMaxLength) is { } tooLong)
            return tooLong;

        await dispatcher.Send(new RelabelEditionImage(editionId, imageId, request.Kind, request.Caption, request.CopyId), ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> ReorderAsync(
        int editionId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<ReorderEditionImagesRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        await dispatcher.Send(new ReorderEditionImages(editionId, request.ImageIds), ct);
        return Results.NoContent();
    }
}

/// <summary>The upload's form: one image, what it shows, and optionally a caption
/// and the copy it is of.</summary>
public sealed record UploadEditionImageForm(IFormFile Image, EditionImageKind Kind, string? Caption, int? CopyId);

public sealed record UploadEditionImageResponse(int ImageId, string Url);

public sealed record RelabelEditionImageRequest(
    [property: System.Text.Json.Serialization.JsonRequired] EditionImageKind Kind,
    string? Caption,
    int? CopyId);

/// <summary>The edition's image ids in the order to show them, each exactly once.</summary>
public sealed record ReorderEditionImagesRequest(
    [property: System.Text.Json.Serialization.JsonRequired] IReadOnlyList<int> ImageIds);
