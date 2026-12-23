using System.Text.Json.Serialization;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Formatting;
using BookTracker.Application.Wishlist;
using BookTracker.Application.Works;
using BookTracker.Data.Models;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Covers;
using BookTracker.Web.Validation;
using Microsoft.AspNetCore.Mvc;

namespace BookTracker.Web.Api;

// The Add page's saves for the Vue front end: what BookAddViewModel's SaveAsync
// and AddCopyToExistingAsync do.
public static class BookEndpoints
{
    public static IEndpointRouteBuilder MapBookEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/books/{bookId:int}", GetBookAsync)
            .WithName("GetBook")
            .Produces<BookDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapGet("/books/{bookId:int}/edit-form", GetEditFormAsync)
            .WithName("GetBookEditForm")
            .Produces<BookEditFormResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPut("/books/{bookId:int}", UpdateBookAsync)
            .Accepts<UpdateBookRequest>("application/json")
            .WithName("UpdateBookDetails")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapDelete("/books/{bookId:int}", DeleteBookAsync)
            .WithName("DeleteBook")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPut("/books/{bookId:int}/rating", SetRatingAsync)
            .Accepts<SetRatingRequest>("application/json")
            .WithName("SetBookRating")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPut("/books/{bookId:int}/status", SetStatusAsync)
            .Accepts<SetStatusRequest>("application/json")
            .WithName("SetBookStatus")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPut("/books/{bookId:int}/collection-state", SetCollectionStateAsync)
            .Accepts<SetCollectionStateRequest>("application/json")
            .WithName("SetBookCollectionState")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPut("/books/{bookId:int}/mark-read", MarkReadAsync)
            .Accepts<MarkReadRequest>("application/json")
            .WithName("MarkBookRead")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPut("/books/{bookId:int}/notes", SetNotesAsync)
            .Accepts<SetNotesRequest>("application/json")
            .WithName("SetBookNotes")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/books/{bookId:int}/tags", AddTagAsync)
            .Accepts<AddTagRequest>("application/json")
            .WithName("AddBookTag")
            .Produces<TagDetail>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapDelete("/books/{bookId:int}/tags/{tagId:int}", RemoveTagAsync)
            .WithName("RemoveBookTag")
            .Produces(StatusCodes.Status204NoContent);
        app.MapDelete("/books/{bookId:int}/works/{workId:int}", RemoveWorkAsync)
            .WithName("RemoveWorkFromBook")
            .Produces<RemoveWorkResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        // Form binding adds antiforgery metadata the Vue client has no token for;
        // see LookupEndpoints for why DisableAntiforgery is safe here.
        app.MapPost("/books/{bookId:int}/contents/photos", ReadContentsPhotosAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(MaxContentsPhotos * LookupEndpoints.MaxPhotoBytes + 1024 * 1024))
            .Accepts<ContentsPhotosForm>("multipart/form-data")
            .RequireRateLimiting(OnlineEndpoints.RateLimitPolicy)
            .WithName("ReadBookContentsPhotos")
            .Produces<ContentsPhotosResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        app.MapPut("/books/{bookId:int}/works/order", ReorderWorksAsync)
            .Accepts<ReorderWorksRequest>("application/json")
            .WithName("ReorderBookWorks")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/books/{bookId:int}/works/attach", AttachWorkAsync)
            .Accepts<AttachWorkRequest>("application/json")
            .WithName("AttachWorkToBook")
            .Produces<AttachWorkResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/books/{bookId:int}/works", CreateWorkAsync)
            .Accepts<CreateWorkRequest>("application/json")
            .WithName("CreateWorkOnBook")
            .Produces<CreateWorkResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/books/{bookId:int}/works/batch", AttachWorksAsync)
            .Accepts<AttachWorksRequest>("application/json")
            .WithName("AttachWorksToBook")
            .Produces<AttachWorksResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/books/contents/parse", ParseContents)
            .Accepts<ParseContentsRequest>("application/json")
            .WithMetadata(new RequestSizeLimitAttribute(MaxContentsRequestBytes))
            .WithName("ParseBookContents")
            .Produces<ParseContentsResponse>()
            .ProducesValidationProblem();
        app.MapPost("/books/{bookId:int}/works/contents", AddContentsAsync)
            .Accepts<AddContentsRequest>("application/json")
            .WithMetadata(new RequestSizeLimitAttribute(MaxContentsRequestBytes))
            .WithName("AddContentsToBook")
            .Produces<AddContentsResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapGet("/tags/suggestions", GetTagSuggestionsAsync)
            .WithName("GetTagSuggestions")
            .Produces<IReadOnlyList<string>>();
        app.MapPost("/books", CreateBookAsync)
            .Accepts<CreateBookRequest>("application/json")
            .WithName("CreateBook")
            .Produces<CreateBookResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/books/{bookId:int}/fill-placeholder", FillPlaceholderAsync)
            .Accepts<FillPlaceholderRequest>("application/json")
            .WithName("FillPlaceholderVolume")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/books/{bookId:int}/cover", UploadCoverAsync)
            // Form binding adds antiforgery metadata, which the Vue client has no
            // token for; the /api group's X-Requested-With and Sec-Fetch-Site
            // filter (ApiGroup) is the cross-site defence (ADR section 4).
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(MaxCoverRequestBytes))
            .Accepts<UploadCoverForm>("multipart/form-data")
            .WithName("UploadBookCover")
            .Produces<UploadCoverResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        app.MapPost("/editions/{editionId:int}/copies", AddCopyAsync)
            .Accepts<AddCopyRequest>("application/json")
            .WithName("AddCopyToEdition")
            .Produces<AddCopyResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        // The Bulk add page's save-time re-check: a second scan of an ISBN accepted
        // earlier adds a copy rather than a second book.
        app.MapPost("/books/scanned-copies", AddScannedCopyAsync)
            .Accepts<ScannedCopyRequest>("application/json")
            .WithName("AddScannedCopy")
            .Produces<AddCopyResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        return app;
    }

    // The book detail page's read model as the query returns it. The query
    // answers null for a missing book and for a soft-deleted one alike.
    internal static async Task<IResult> GetBookAsync(int bookId, IDispatcher dispatcher, CancellationToken ct)
    {
        var detail = await dispatcher.Query(new GetBookDetail(bookId), ct);
        return detail is null
            ? Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found",
                detail: "That book was not found.")
            : Results.Ok(detail);
    }

    // What the Edit details dialog prefills from. The series order comes as the
    // text the save parses, and only when the book is in a series (a series
    // delete leaves a stale order behind).
    internal static async Task<IResult> GetEditFormAsync(int bookId, IDispatcher dispatcher, CancellationToken ct)
    {
        var form = await dispatcher.Query(new GetBookEditForm(bookId), ct);
        return form is null
            ? NotFound()
            : Results.Ok(new BookEditFormResponse(
                form.Id,
                form.Title,
                form.Category,
                form.DefaultCoverArtUrl,
                form.SeriesId,
                form.SeriesId is null ? null : SeriesOrderParser.Format(form.SeriesOrder, form.SeriesOrderDisplay),
                form.Synopsis));
    }

    // BookEditDialogViewModel.SaveAsync: the cover URL as stored stays saveable
    // while unchanged, an edited one has to be acceptable; the order is parsed
    // here and only kept when a series is chosen. A domain refusal (title,
    // synopsis length) is the filter's 409.
    internal static async Task<IResult> UpdateBookAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<UpdateBookRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (string.IsNullOrWhiteSpace(request.Title))
            return ApiProblemDetails.Invalid("title", "Title is required.");
        if (!Enum.IsDefined(request.Category))
            return ApiProblemDetails.Invalid("category", "That is not a category.");
        if (ApiProblemDetails.FirstTooLong(
                ("title", request.Title, Book.TitleMaxLength),
                ("coverUrl", request.CoverUrl, Book.CoverUrlMaxLength)) is { } tooLong)
            return tooLong;

        var stored = await dispatcher.Query(new GetBookEditForm(bookId), ct);
        if (stored is null) return NotFound();
        var unchanged = string.Equals(request.CoverUrl?.Trim(), stored.DefaultCoverArtUrl?.Trim(), StringComparison.Ordinal);
        if (!unchanged && !CoverFetchPolicy.IsAcceptableCoverUrl(request.CoverUrl))
            return ApiProblemDetails.Invalid("coverUrl", CoverUrlAttribute.Message);

        int? order = null;
        string? orderDisplay = null;
        if (request.SeriesId.HasValue)
            (order, orderDisplay) = SeriesOrderParser.Parse(request.SeriesOrder);

        await dispatcher.Send(new UpdateBookDetails(
            bookId,
            request.Title,
            request.Category,
            string.IsNullOrWhiteSpace(request.CoverUrl) ? null : request.CoverUrl.Trim(),
            request.SeriesId,
            order,
            orderDisplay,
            request.Synopsis), ct);
        return Results.NoContent();
    }

    // The domain refuses while a copy is lent out; that is the filter's 409 with
    // the entity's message.
    internal static async Task<IResult> DeleteBookAsync(int bookId, IDispatcher dispatcher, CancellationToken ct)
    {
        await dispatcher.Send(new DeleteBook(bookId), ct);
        return Results.NoContent();
    }

    private static IResult NotFound() => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Not found",
        detail: "That book was not found.");

    // The Blazor page's RateBook, rejecting an out-of-range rating as a
    // validation problem rather than the domain rule's 409.
    internal static async Task<IResult> SetRatingAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<SetRatingRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (request.Rating is < 0 or > 5)
            return ApiProblemDetails.Invalid("rating", "Rating must be between 0 and 5.");

        await dispatcher.Send(new RateBook(bookId, request.Rating), ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> SetStatusAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<SetStatusRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (!Enum.IsDefined(request.Status))
            return ApiProblemDetails.Invalid("status", "That is not a reading status.");

        await dispatcher.Send(new SetBookStatus(bookId, request.Status), ct);
        return Results.NoContent();
    }

    // Drew's answer to "is this a collection": NotVerified, Verified or
    // NotACollection by name. NothingSaid and Suspected are not his to choose.
    internal static async Task<IResult> SetCollectionStateAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<SetCollectionStateRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (!Book.IsChosenCollectionState(request.State))
            return ApiProblemDetails.Invalid("state", "Use NotVerified, Verified or NotACollection.");

        await dispatcher.Send(new SetBookCollectionState(bookId, request.State), ct);
        return Results.NoContent();
    }

    // The Blazor list's mark-as-read gesture: status Read plus a rating (0 to 5,
    // 0 leaving the book unrated) and optional notes, applied atomically.
    internal static async Task<IResult> MarkReadAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<MarkReadRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (request.Rating is < 0 or > 5)
            return ApiProblemDetails.Invalid("rating", "Rating must be between 0 and 5.");

        await dispatcher.Send(new MarkBookRead(bookId, request.Rating, request.Notes), ct);
        return Results.NoContent();
    }

    // Notes are trimmed, and blank clears them, in the entity.
    internal static async Task<IResult> SetNotesAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<SetNotesRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        await dispatcher.Send(new UpdateBookNotes(bookId, request.Notes), ct);
        return Results.NoContent();
    }

    // The command answers null for a blank name and for a missing book alike.
    internal static async Task<IResult> AddTagAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AddTagRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (string.IsNullOrWhiteSpace(request.Name))
            return ApiProblemDetails.Invalid("name", "Enter a tag name.");
        if (ApiProblemDetails.TooLong("name", request.Name, Tag.NameMaxLength) is { } tooLong)
            return tooLong;

        var tag = await dispatcher.Send(new AddTagToBook(bookId, request.Name), ct);
        return tag is null
            ? Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found",
                detail: "That book was not found.")
            : Results.Ok(tag);
    }

    // Idempotent: a tag already gone from the book is still a success.
    internal static async Task<IResult> RemoveTagAsync(int bookId, int tagId, IDispatcher dispatcher, CancellationToken ct)
    {
        await dispatcher.Send(new RemoveTagFromBook(bookId, tagId), ct);
        return Results.NoContent();
    }

    internal const int MaxContentsPhotos = 4;

    // Reads a contents page and compares it with the book's works; saves nothing.
    // A failing provider is a 502 with a fixed detail, its exception text only logged.
    internal static async Task<IResult> ReadContentsPhotosAsync(
        int bookId,
        HttpRequest request,
        [FromServices] IDispatcher dispatcher,
        [FromServices] AIProviderFactory aiFactory,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken ct,
        [FromQuery] AIProvider? provider = null)
    {
        if (aiFactory.AvailableProviders.Count == 0)
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Photo reading is not available",
                detail: "No AI provider is configured to read photos.");
        if (LookupEndpoints.UseProvider(aiFactory, provider) is { } providerProblem) return providerProblem;

        var (form, formProblem) = await ApiProblemDetails.ReadFormAsync(request, ct);
        if (formProblem is not null) return formProblem;
        var (photos, photoProblem) = await LookupEndpoints.ReadJpegPhotosAsync(form!, "photos", 1, MaxContentsPhotos, ct);
        if (photoProblem is not null) return photoProblem;

        var works = await dispatcher.Query(new GetContentsPageWorks(bookId), ct);
        if (works is null)
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found",
                detail: "That book was not found.");

        ContentsPageReading? reading;
        try
        {
            reading = await aiFactory.GetService().ReadContentsFromImagesAsync([.. photos!.Select(Convert.ToBase64String)], ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AiEndpoints.Log(loggerFactory).LogWarning(ex, "Contents page read failed");
            return Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "AI request failed",
                detail: "The AI provider could not answer; try again.");
        }

        if (reading is null || reading.Lines.Count == 0)
            return Results.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Unreadable photo",
                detail: "Couldn't read a contents list from that photo. Try a clearer shot of the page.");

        var comparison = ContentsPageComparison.Compare(
            [.. reading.Lines.Select(l => new ContentsEntry(l.Title, l.Author, l.Unreadable))],
            works.BookWorks,
            works.LibraryWorks);
        return Results.Ok(new ContentsPhotosResponse(
            reading.LooksLikeChapters,
            [.. comparison.Lines.Select(l => new ContentsPhotoLine(
                l.Entry.Title, l.Entry.Author, l.Entry.Unreadable, l.Status,
                l.Matched?.Id, l.Matched?.Title, l.Matched?.Author))],
            [.. comparison.NotOnPage.Select(w => new ContentsBookWork(w.Id, w.Title, w.Author))]));
    }

    // A book keeps at least one work, so the only work is refused with a 409; the
    // detail read answers the count and whether the work is on this book at all.
    // The command still answers null if the work goes between that read and the write.
    internal static async Task<IResult> RemoveWorkAsync(
        int bookId, int workId, IDispatcher dispatcher, CancellationToken ct)
    {
        var detail = await dispatcher.Query(new GetBookDetail(bookId), ct);
        if (detail is null) return NotFound();
        if (detail.Works.All(w => w.Id != workId)) return WorkNotOnBook();
        if (detail.Works.Count < 2)
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Conflict",
                detail: "A book must keep at least one work.");

        var title = await dispatcher.Send(new RemoveWorkFromBook(bookId, workId), ct);
        return title is null ? WorkNotOnBook() : Results.Ok(new RemoveWorkResponse(title));
    }

    private static IResult WorkNotOnBook() => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Not found",
        detail: "That work is not on this book.");

    // The full order the page shows; the command keeps works left out after the
    // listed ones.
    internal static async Task<IResult> ReorderWorksAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<ReorderWorksRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (request.WorkIds is null)
            return ApiProblemDetails.Invalid("workIds", "The work ids are required.");

        return await dispatcher.Send(new ReorderWorks(bookId, request.WorkIds), ct)
            ? Results.NoContent()
            : NotFound();
    }

    // The command answers null when the book or work is gone or the work is
    // already on the book, so the one 404 says all three.
    internal static async Task<IResult> AttachWorkAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AttachWorkRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        var title = await dispatcher.Send(new AttachWorkToBook(bookId, request.WorkId), ct);
        return title is null
            ? Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found",
                detail: "That book or work was not found, or the work is already on this book.")
            : Results.Ok(new AttachWorkResponse(title));
    }

    // The command answers null for a missing book and, silently, for a work with
    // no author and no other contributor; the checks here and the detail read tell
    // those apart, and an unreadable date is a validation problem rather than no date.
    internal static async Task<IResult> CreateWorkAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<CreateWorkRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (string.IsNullOrWhiteSpace(request.Title))
            return ApiProblemDetails.Invalid("title", "Title is required.");
        if (ApiProblemDetails.TooLong("title", request.Title, Book.TitleMaxLength) is { } tooLong)
            return tooLong;

        var authors = (request.Authors ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
        var contributors = (request.Contributors ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c.Name))
            .ToList();
        if (contributors.Any(c => !Enum.IsDefined(c.Role)))
            return ApiProblemDetails.Invalid("contributors", "That is not a contributor role.");
        if (contributors.Any(c => c.Role == AuthorRole.Author))
            return ApiProblemDetails.Invalid("contributors", "Authors go in the authors list, not the other contributors.");
        if (authors.Count == 0 && contributors.Count == 0)
            return ApiProblemDetails.Invalid("authors", "Add an author or another contributor.");

        var firstPublished = PartialDateParser.TryParse(request.FirstPublished);
        if (firstPublished is null)
            return ApiProblemDetails.Invalid("firstPublished", "Couldn't read that date. Try 1973, 1973-10 or 1973-10-12.");

        if (await dispatcher.Query(new GetBookDetail(bookId), ct) is null) return NotFound();

        var workId = await dispatcher.Send(new CreateWorkOnBook(
            bookId,
            request.Title,
            request.Subtitle,
            authors,
            contributors,
            firstPublished.Date,
            firstPublished.Precision,
            request.GenreIds ?? []), ct);
        return workId is int id
            ? TypedResults.Created((string?)null, new CreateWorkResponse(id))
            : NotFound();
    }

    // The compendium flow: rows attach in order, existing works by id and new ones
    // from their fields. The command throws for no usable row and for a new row
    // with no credit; both are checked here first so they answer 400 naming the
    // row, and a row already on the book is skipped, so Added can be 0.
    internal static async Task<IResult> AttachWorksAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AttachWorksRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        var sharedAuthors = (request.SharedAuthors ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
        var rows = new List<WorkRow>();
        foreach (var (row, index) in (request.Rows ?? []).Select((r, i) => (r, i)))
        {
            var prefix = $"rows[{index}]";
            if (row.AttachedWorkId is null && string.IsNullOrWhiteSpace(row.Title)) continue;

            if (ApiProblemDetails.TooLong($"{prefix}.title", row.Title, Book.TitleMaxLength) is { } tooLong)
                return tooLong;
            var authors = (row.Authors ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
            var contributors = (row.Contributors ?? []).Where(c => !string.IsNullOrWhiteSpace(c.Name)).ToList();
            if (contributors.Any(c => !Enum.IsDefined(c.Role)))
                return ApiProblemDetails.Invalid($"{prefix}.contributors", "That is not a contributor role.");
            if (contributors.Any(c => c.Role == AuthorRole.Author))
                return ApiProblemDetails.Invalid($"{prefix}.contributors", "Authors go in the authors list, not the other contributors.");
            var firstPublished = ParseDate(row.FirstPublished, $"{prefix}.firstPublished", out var dateProblem);
            if (dateProblem is not null) return dateProblem;
            if (row.AttachedWorkId is null
                && (request.SingleAuthor ? sharedAuthors.Count : authors.Count) == 0
                && contributors.Count == 0)
                return ApiProblemDetails.Invalid($"{prefix}.authors", "Add an author or another contributor.");

            rows.Add(new WorkRow(
                row.AttachedWorkId,
                row.Title,
                row.Subtitle,
                firstPublished.Date,
                firstPublished.Precision,
                authors,
                contributors,
                row.GenreIds ?? []));
        }
        if (rows.Count == 0)
            return ApiProblemDetails.Invalid("rows", "Add at least one work: type a title for a new work, or pick an existing one.");

        if (await dispatcher.Query(new GetBookDetail(bookId), ct) is null) return NotFound();

        var added = await dispatcher.Send(new AttachWorksToBook(
            bookId,
            rows,
            request.SingleAuthor,
            request.SingleGenre,
            sharedAuthors,
            request.SharedGenreIds ?? []), ct);
        return Results.Ok(new AttachWorksResponse(added));
    }

    // Reads pasted contents text into one line per work; the rules live in
    // ContentsParser so the page never reimplements them.
    internal static async Task<IResult> ParseContents(HttpContext context, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<ParseContentsRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (ContentsParser.ExceedsMaxLines(request.Text))
            return ApiProblemDetails.Invalid("text", ContentsParser.TooManyLinesMessage);
        return Results.Ok(new ParseContentsResponse(ContentsParser.Parse(request.Text)
            .Select(l => new ContentsLineBody(l.Title, l.Author)).ToList()));
    }

    // The hand-typed table of contents: one new Work per line not already on the
    // book. What the command would refuse without the database (no line, a
    // too-long title or author, a line with no author and no default) answers 400
    // naming the line first; a line whose title is already on the book is skipped
    // by the command, so a missing author is only flagged when the line is new.
    internal static async Task<IResult> AddContentsAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AddContentsRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        if (request.Lines?.Count > ContentsParser.MaxLines)
            return ApiProblemDetails.Invalid("lines", ContentsParser.TooManyLinesMessage);
        if (ApiProblemDetails.TooLong("defaultAuthor", request.DefaultAuthor, 200) is { } defaultTooLong)
            return defaultTooLong;
        var defaultAuthor = string.IsNullOrWhiteSpace(request.DefaultAuthor) ? null : request.DefaultAuthor.Trim();

        var lines = new List<(ContentsLine Line, int Index)>();
        foreach (var (line, index) in (request.Lines ?? []).Select((l, i) => (l, i)))
        {
            if (line is null || string.IsNullOrWhiteSpace(line.Title)) continue;
            if (ApiProblemDetails.TooLong($"lines[{index}].title", line.Title, Book.TitleMaxLength) is { } titleTooLong)
                return titleTooLong;
            if (ApiProblemDetails.TooLong($"lines[{index}].author", line.Author, 200) is { } authorTooLong)
                return authorTooLong;
            lines.Add((new ContentsLine(line.Title.Trim(), line.Author), index));
        }
        if (lines.Count == 0)
            return ApiProblemDetails.Invalid("lines", "Add at least one line with a title.");

        var detail = await dispatcher.Query(new GetBookDetail(bookId), ct);
        if (detail is null) return NotFound();

        // Only a line that would be added needs an author: not one already on the
        // book (or repeating an earlier line), which the command skips.
        var seen = detail.Works.Select(w => w.Title.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (line, index) in lines)
        {
            if (seen.Add(line.Title) && defaultAuthor is null && string.IsNullOrWhiteSpace(line.Author))
                return ApiProblemDetails.Invalid($"lines[{index}].author",
                    "Add an author to this line or fill in the default author.");
        }

        var result = await dispatcher.Send(
            new AddContentsToBook(bookId, lines.Select(l => l.Line).ToList(), defaultAuthor), ct);
        return Results.Ok(new AddContentsResponse(result.Added, result.Skipped));
    }

    // Existing tag names containing the text, as the page's tag box suggests them.
    internal static async Task<IResult> GetTagSuggestionsAsync(string? q, IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetTagSuggestions(q ?? ""), ct));

    internal static async Task<IResult> CreateBookAsync(
        HttpContext context,
        IDispatcher dispatcher,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var (request, bodyProblem) = await ApiProblemDetails.ReadBodyAsync<CreateBookRequest>(context, ct);
        if (bodyProblem is not null) return bodyProblem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if ((request.Work is null) == (request.Collection is null))
            return ApiProblemDetails.Invalid("work", "Send either a work or a collection, not both and not neither.");
        if (request.Edition is null)
            return ApiProblemDetails.Invalid("edition", "The edition is required.");
        if (ApiProblemDetails.FirstTooLong(
                ("title", request.Title, Book.TitleMaxLength),
                ("work.title", request.Work?.Title, Book.TitleMaxLength),
                ("defaultCoverArtUrl", request.DefaultCoverArtUrl, Book.CoverUrlMaxLength),
                ("edition.coverUrl", request.Edition.CoverUrl, Book.CoverUrlMaxLength),
                ("edition.publisher", request.Edition.Publisher, Publisher.NameMaxLength)) is { } tooLong)
            return tooLong;
        var longRow = (request.Collection?.Rows ?? [])
            .Select((row, index) => ApiProblemDetails.TooLong($"collection.rows[{index}].title", row.Title, Book.TitleMaxLength))
            .FirstOrDefault(p => p is not null);
        if (longRow is not null) return longRow;
        if (!CoverFetchPolicy.IsAcceptableCoverUrl(request.DefaultCoverArtUrl))
            return ApiProblemDetails.Invalid("defaultCoverArtUrl", CoverUrlAttribute.Message);
        if (!CoverFetchPolicy.IsAcceptableCoverUrl(request.Edition.CoverUrl))
            return ApiProblemDetails.Invalid("edition.coverUrl", CoverUrlAttribute.Message);

        var tagNames = NormaliseTags(request.Tags, out var tagsProblem);
        if (tagsProblem is not null) return tagsProblem;

        var datePrinted = ParseDate(request.Edition.DatePrinted, "edition.datePrinted", out var datePrintedProblem);
        if (datePrintedProblem is not null) return datePrintedProblem;

        NewBookWorks works;
        if (request.Work is { } work)
        {
            var firstPublished = ParseDate(work.FirstPublished, "work.firstPublished", out var problem);
            if (problem is not null) return problem;
            var synopsis = string.IsNullOrWhiteSpace(work.Synopsis) ? null : work.Synopsis;
            works = new SingleWork(
                string.IsNullOrWhiteSpace(work.Title) ? request.Title ?? string.Empty : work.Title,
                work.Subtitle,
                firstPublished.Date,
                firstPublished.Precision,
                work.Authors ?? [],
                work.Contributors ?? [],
                work.GenreIds ?? [],
                synopsis,
                synopsis is null ? SynopsisSource.None
                    : work.SynopsisSource == SynopsisSource.None ? SynopsisSource.Manual : work.SynopsisSource);
        }
        else
        {
            var collection = request.Collection!;
            var rows = new List<WorkRow>();
            foreach (var (row, index) in (collection.Rows ?? []).Select((r, i) => (r, i)))
            {
                var firstPublished = ParseDate(row.FirstPublished, $"collection.rows[{index}].firstPublished", out var problem);
                if (problem is not null) return problem;
                rows.Add(new WorkRow(
                    row.AttachedWorkId,
                    row.Title,
                    row.Subtitle,
                    firstPublished.Date,
                    firstPublished.Precision,
                    row.Authors ?? [],
                    row.Contributors ?? [],
                    row.GenreIds ?? []));
            }
            works = new WorkCollection(
                rows,
                collection.SingleAuthor,
                collection.SingleGenre,
                collection.SharedAuthors ?? [],
                collection.SharedGenreIds ?? []);
        }

        var edition = request.Edition;
        var series = request.Series;
        var bookId = await dispatcher.Send(new CreateBook(
            new NewBook(
                request.Title ?? string.Empty,
                request.Category,
                request.Status,
                request.Rating,
                request.Notes,
                request.DefaultCoverArtUrl),
            works,
            new NewEdition(
                edition.Isbn,
                edition.Format,
                edition.EditionNumber,
                datePrinted.Date,
                datePrinted.Precision,
                edition.Publisher,
                edition.CoverUrl),
            request.CopyCondition,
            new SeriesChoice(series?.SeriesId, series?.Name, series?.OrderLabel),
            tagNames), ct);

        // No Location header: the resource URLs are Blazor pages or have no route.
        return TypedResults.Created((string?)null, new CreateBookResponse(
            bookId, await ResolveWishlistMessageAsync(dispatcher, loggerFactory, edition.Isbn, ct)));
    }

    // The Add page's save when the user chose to fill a placeholder volume rather
    // than add a new book. A book that is not (or no longer) a placeholder, or an
    // ISBN already in the library, is the filter's 409; a missing book its 404.
    internal static async Task<IResult> FillPlaceholderAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<FillPlaceholderRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (string.IsNullOrWhiteSpace(request.Title))
            return ApiProblemDetails.Invalid("title", "Title is required.");
        if (string.IsNullOrWhiteSpace(request.Isbn))
            return ApiProblemDetails.Invalid("isbn", "An ISBN is required.");
        if (!Enum.IsDefined(request.Format))
            return ApiProblemDetails.Invalid("format", "That format is not recognised.");
        if (ApiProblemDetails.FirstTooLong(
                ("title", request.Title, Book.TitleMaxLength),
                ("workTitle", request.WorkTitle, Book.TitleMaxLength),
                ("subtitle", request.Subtitle, 300),
                ("coverUrl", request.CoverUrl, Book.CoverUrlMaxLength),
                ("editionCoverUrl", request.EditionCoverUrl, Book.CoverUrlMaxLength),
                ("publisher", request.Publisher, Publisher.NameMaxLength)) is { } tooLong)
            return tooLong;
        if (!CoverFetchPolicy.IsAcceptableCoverUrl(request.CoverUrl))
            return ApiProblemDetails.Invalid("coverUrl", CoverUrlAttribute.Message);
        if (!CoverFetchPolicy.IsAcceptableCoverUrl(request.EditionCoverUrl))
            return ApiProblemDetails.Invalid("editionCoverUrl", CoverUrlAttribute.Message);

        var authors = (request.Authors ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
        var contributors = (request.Contributors ?? []).Where(c => !string.IsNullOrWhiteSpace(c.Name)).ToList();
        if (contributors.Any(c => !Enum.IsDefined(c.Role)))
            return ApiProblemDetails.Invalid("contributors", "That is not a contributor role.");
        if (authors.Count == 0 && contributors.Count == 0)
            return ApiProblemDetails.Invalid("authors", "Add an author or another contributor.");
        var datePrinted = ParseDate(request.DatePrinted, "datePrinted", out var dateProblem);
        if (dateProblem is not null) return dateProblem;

        await dispatcher.Send(new FillPlaceholderVolume(
            bookId,
            request.Title,
            string.IsNullOrWhiteSpace(request.WorkTitle) ? null : request.WorkTitle.Trim(),
            request.Subtitle,
            authors,
            contributors,
            request.Isbn,
            request.Format,
            datePrinted.Date,
            datePrinted.Precision,
            request.Publisher,
            string.IsNullOrWhiteSpace(request.CoverUrl) ? null : request.CoverUrl.Trim(),
            string.IsNullOrWhiteSpace(request.EditionCoverUrl) ? null : request.EditionCoverUrl.Trim()), ct);
        return Results.NoContent();
    }

    internal const long MaxContentsRequestBytes = 256 * 1024;
    internal const long MaxCoverRequestBytes = LookupEndpoints.MaxPhotoBytes + 1024 * 1024;

    // The book is already saved, so a failure here never undoes it. The photo
    // becomes the cover of the first edition and of the book, as the Add page's
    // AttachCoverPhotoAsync does.
    internal static async Task<IResult> UploadCoverAsync(
        int bookId,
        HttpRequest request,
        [FromServices] CoverPhotoUploader uploader,
        IDispatcher dispatcher,
        CancellationToken ct)
    {
        var (form, formProblem) = await ApiProblemDetails.ReadFormAsync(request, ct);
        if (formProblem is not null) return formProblem;
        var (file, problem) = CheckCoverPhoto(form!.Files.GetFiles("cover"), uploader);
        if (problem is not null) return problem;

        var detail = await dispatcher.Query(new GetBookDetail(bookId), ct);
        var editionId = detail?.Editions.FirstOrDefault()?.Id;
        if (editionId is not int id)
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found",
                detail: "That book was not found or has no edition to attach a cover to.");

        var (url, failure) = await StoreCoverPhotoAsync(file!, uploader, id, ct);
        if (failure is not null) return failure;

        await dispatcher.Send(new SetEditionCover(id, url!, IsUserSupplied: true), ct);
        await dispatcher.Send(new SetBookCover(bookId, url!), ct);
        return Results.Ok(new UploadCoverResponse(url!));
    }

    // The checks both cover uploads make before anything is read: storage is
    // configured and exactly one JPEG within the size cap was sent.
    internal static (IFormFile? File, IResult? Problem) CheckCoverPhoto(IReadOnlyList<IFormFile> cover, CoverPhotoUploader uploader)
    {
        if (!uploader.IsEnabled)
            return (null, Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Cover storage is not available",
                detail: "Cover storage is not configured."));

        if (cover.Count != 1)
            return (null, ApiProblemDetails.Invalid("cover", "Send exactly one cover photo."));
        var file = cover[0];
        if (!string.Equals(file.ContentType, "image/jpeg", StringComparison.OrdinalIgnoreCase))
            return (null, ApiProblemDetails.Invalid("cover", "The cover photo must be a JPEG image."));
        if (file.Length > LookupEndpoints.MaxPhotoBytes)
            return (null, ApiProblemDetails.Invalid("cover", $"The cover photo must be at most {LookupEndpoints.MaxPhotoBytes / (1024 * 1024)} MiB."));
        return (file, null);
    }

    // Reads the checked photo and uploads it for the edition; an image the
    // processor refuses (unreadable, or over the pixel cap) is a 400 and any
    // other failure from the uploader is the 502.
    internal static async Task<(string? Url, IResult? Problem)> StoreCoverPhotoAsync(
        IFormFile file, CoverPhotoUploader uploader, int editionId, CancellationToken ct)
    {
        byte[] bytes;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream((int)file.Length))
        {
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        var upload = await uploader.UploadAsync(bytes, file.ContentType, editionId, ct);
        if (upload.ImageRefused)
            return (null, ApiProblemDetails.Invalid("cover", upload.ErrorMessage!));
        return upload.Success
            ? (upload.NewUrl, null)
            : (null, Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Cover upload failed",
                detail: upload.ErrorMessage));
    }

    internal static async Task<IResult> AddCopyAsync(
        int editionId,
        HttpContext context,
        IDispatcher dispatcher,
        CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AddCopyRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        var copyId = await dispatcher.Send(
            new AddCopyToEdition(editionId, request.Condition, request.DateAcquired, request.Notes, request.Label), ct);
        return TypedResults.Created((string?)null, new AddCopyResponse(copyId));
    }

    internal static async Task<IResult> AddScannedCopyAsync(
        HttpContext context,
        IDispatcher dispatcher,
        CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<ScannedCopyRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        var isbn = request.Isbn?.Trim();
        if (string.IsNullOrEmpty(isbn))
            return ApiProblemDetails.Invalid("isbn", "An ISBN is required.");
        var tagNames = NormaliseTags(request.Tags, out var tagsProblem);
        if (tagsProblem is not null) return tagsProblem;

        var copyId = await dispatcher.Send(new AddScannedCopy(isbn, tagNames), ct);
        return copyId is { } id
            ? TypedResults.Created((string?)null, new AddCopyResponse(id))
            : Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found",
                detail: "No edition has that ISBN.");
    }

    // Trimmed, non-blank, distinct ignoring case, in the order given; a name over
    // the limit is a problem on tags[i].
    private static IReadOnlyList<string> NormaliseTags(IReadOnlyList<string>? tags, out IResult? problem)
    {
        problem = null;
        var names = new List<string>();
        for (var index = 0; index < (tags?.Count ?? 0); index++)
        {
            problem = ApiProblemDetails.TooLong($"tags[{index}]", tags![index], Tag.NameMaxLength);
            if (problem is not null) return [];
            var name = tags[index]?.Trim();
            if (!string.IsNullOrEmpty(name) && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                names.Add(name);
        }
        return names;
    }

    // The book is already saved when this runs, so a failure is logged and never
    // fails the save.
    private static async Task<string?> ResolveWishlistMessageAsync(
        IDispatcher dispatcher, ILoggerFactory loggerFactory, string? isbn, CancellationToken ct)
    {
        try
        {
            return (await dispatcher.Send(new ResolveWishlistHit(isbn), ct)).Message;
        }
        catch (Exception ex)
        {
            loggerFactory.CreateLogger(typeof(BookEndpoints))
                .LogWarning(ex, "Resolving the wishlist for ISBN {Isbn} failed after the book was saved", isbn);
            return null;
        }
    }

    // Blank text is no date; text the parser cannot read is a validation problem
    // here, where the Add page would drop it silently.
    private static PartialDate ParseDate(string? text, string field, out IResult? problem)
    {
        var parsed = PartialDateParser.TryParse(text);
        problem = parsed is null ? ApiProblemDetails.Invalid(field, "Couldn't read that date. Try 1973, 1973-10 or 1973-10-12.") : null;
        return parsed ?? PartialDate.Empty;
    }
}

/// <summary>The multipart body of a contents page read, for the API document only.</summary>
public sealed record ContentsPhotosForm(IFormFileCollection Photos);

/// <summary>
/// What a contents page read found, in page order. <see cref="LooksLikeChapters"/> is set when
/// the list reads as one story's chapters. <see cref="NotOnPage"/> is the book's works no line
/// matched, for information.
/// </summary>
public sealed record ContentsPhotosResponse(
    bool LooksLikeChapters,
    IReadOnlyList<ContentsPhotoLine> Lines,
    IReadOnlyList<ContentsBookWork> NotOnPage);

/// <summary>One printed line. <see cref="Author"/> is only what the page prints. The matched work
/// is the book's own for OnBook and a library work for ExistingWork, and none for New.</summary>
public sealed record ContentsPhotoLine(
    string Title,
    string? Author,
    bool Unreadable,
    ContentsLineStatus Status,
    int? MatchedWorkId,
    string? MatchedWorkTitle,
    string? MatchedWorkAuthor);

public sealed record ContentsBookWork(int Id, string Title, string? Author);

/// <summary>Exactly one of <see cref="Work"/> and <see cref="Collection"/> is sent.
/// Dates are free text, as typed on the Add page.</summary>
public sealed record CreateBookRequest(
    string? Title,
    BookCategory Category,
    BookStatus Status,
    int Rating,
    string? Notes,
    string? DefaultCoverArtUrl,
    SingleWorkRequest? Work,
    CollectionRequest? Collection,
    NewEditionRequest? Edition,
    [property: JsonRequired] BookCondition CopyCondition,
    SeriesRequest? Series,
    IReadOnlyList<string>? Tags = null);

/// <summary>The one Work of a single-work book; a blank title falls back to the
/// book's. A blank synopsis means none; a synopsis sent with source None is Manual.</summary>
public sealed record SingleWorkRequest(
    string? Title,
    string? Subtitle,
    string? FirstPublished,
    IReadOnlyList<string>? Authors,
    IReadOnlyList<ContributorInput>? Contributors,
    IReadOnlyList<int>? GenreIds,
    string? Synopsis,
    SynopsisSource SynopsisSource);

public sealed record CollectionRequest(
    IReadOnlyList<CollectionRowRequest>? Rows,
    bool SingleAuthor,
    bool SingleGenre,
    IReadOnlyList<string>? SharedAuthors,
    IReadOnlyList<int>? SharedGenreIds);

/// <summary>An existing Work to attach (<see cref="AttachedWorkId"/> set) or a new one.</summary>
public sealed record CollectionRowRequest(
    int? AttachedWorkId,
    string? Title,
    string? Subtitle,
    string? FirstPublished,
    IReadOnlyList<string>? Authors,
    IReadOnlyList<ContributorInput>? Contributors,
    IReadOnlyList<int>? GenreIds);

public sealed record NewEditionRequest(
    string? Isbn,
    [property: JsonRequired] BookFormat Format,
    int? EditionNumber,
    string? DatePrinted,
    string? Publisher,
    string? CoverUrl);

/// <summary>The Add form's fields for filling a placeholder; the date is free text.</summary>
public sealed record FillPlaceholderRequest(
    string? Title,
    string? WorkTitle,
    string? Subtitle,
    IReadOnlyList<string>? Authors,
    IReadOnlyList<ContributorInput>? Contributors,
    string? Isbn,
    [property: JsonRequired] BookFormat Format,
    string? DatePrinted,
    string? Publisher,
    string? CoverUrl,
    string? EditionCoverUrl);

public sealed record SeriesRequest(int? SeriesId, string? Name, string? OrderLabel);

public sealed record CreateBookResponse(int BookId, string? WishlistMessage);

public sealed record AddCopyRequest([property: JsonRequired] BookCondition Condition, DateTime? DateAcquired, string? Notes, string? Label);

public sealed record AddCopyResponse(int CopyId);

public sealed record ScannedCopyRequest(string? Isbn, IReadOnlyList<string>? Tags = null);

public sealed record BookEditFormResponse(
    int Id,
    string Title,
    BookCategory Category,
    string? CoverUrl,
    int? SeriesId,
    string? SeriesOrder,
    string? Synopsis);

/// <summary>The order is free text ("4.5", "1A"), parsed here. A null
/// <see cref="SeriesId"/> clears the series.</summary>
public sealed record UpdateBookRequest(
    string? Title,
    [property: JsonRequired] BookCategory Category,
    string? CoverUrl,
    int? SeriesId,
    string? SeriesOrder,
    string? Synopsis);

public sealed record SetRatingRequest([property: JsonRequired] int Rating);

public sealed record SetStatusRequest([property: JsonRequired] BookStatus Status);

public sealed record SetCollectionStateRequest([property: JsonRequired] BookCollectionState State);

public sealed record MarkReadRequest([property: JsonRequired] int Rating, string? Notes);

public sealed record SetNotesRequest(string? Notes);

public sealed record AddTagRequest(string? Name);

public sealed record RemoveWorkResponse(string Title);

public sealed record AttachWorkRequest([property: JsonRequired] int WorkId);

public sealed record AttachWorkResponse(string Title);

/// <summary>A new work for the book. The first-published date is free text
/// ("1973", "Oct 1973", "1973-10-12"), parsed here; blank is no date.</summary>
public sealed record CreateWorkRequest(
    string? Title,
    string? Subtitle,
    IReadOnlyList<string>? Authors,
    IReadOnlyList<ContributorInput>? Contributors,
    string? FirstPublished,
    IReadOnlyList<int>? GenreIds);

public sealed record CreateWorkResponse(int WorkId);

/// <summary>Rows of the "Add multiple works" dialog, in the Add page's row shape.
/// With <see cref="SingleAuthor"/> or <see cref="SingleGenre"/> the shared list
/// stands in for each new row's own.</summary>
public sealed record AttachWorksRequest(
    IReadOnlyList<CollectionRowRequest>? Rows,
    bool SingleAuthor,
    bool SingleGenre,
    IReadOnlyList<string>? SharedAuthors,
    IReadOnlyList<int>? SharedGenreIds);

public sealed record AttachWorksResponse(int Added);

public sealed record ParseContentsRequest(string? Text);

public sealed record ContentsLineBody(string Title, string? Author);

public sealed record ParseContentsResponse(IReadOnlyList<ContentsLineBody> Lines);

/// <summary>The Contents dialog's lines; a line with no author takes
/// <see cref="DefaultAuthor"/>.</summary>
public sealed record AddContentsRequest(string? DefaultAuthor, IReadOnlyList<ContentsLineBody?>? Lines);

public sealed record AddContentsResponse(int Added, int Skipped);

public sealed record ReorderWorksRequest(IReadOnlyList<int>? WorkIds);

public sealed record UploadCoverResponse(string CoverUrl);

/// <summary>The multipart body of a cover upload, for the API document only: the
/// handlers read the form themselves, after the cross-site filter.</summary>
public sealed record UploadCoverForm(IFormFileCollection Cover);
