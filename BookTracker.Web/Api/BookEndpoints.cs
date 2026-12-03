using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Formatting;
using BookTracker.Application.Wishlist;
using BookTracker.Application.Works;
using BookTracker.Data.Models;
using BookTracker.Web.Services.Covers;
using BookTracker.Web.Validation;

namespace BookTracker.Web.Api;

// The Add page's saves for the Vue front end: what BookAddViewModel's SaveAsync
// and AddCopyToExistingAsync do.
public static class BookEndpoints
{
    public static IEndpointRouteBuilder MapBookEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/books", CreateBookAsync)
            .WithName("CreateBook")
            .Produces<CreateBookResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/editions/{editionId:int}/copies", AddCopyAsync)
            .WithName("AddCopyToEdition")
            .Produces<AddCopyResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    internal static async Task<IResult> CreateBookAsync(
        CreateBookRequest? request,
        IDispatcher dispatcher,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if ((request.Work is null) == (request.Collection is null))
            return ApiProblemDetails.Invalid("work", "Send either a work or a collection, not both and not neither.");
        if (request.Edition is null)
            return ApiProblemDetails.Invalid("edition", "The edition is required.");
        if (!CoverFetchPolicy.IsAcceptableCoverUrl(request.DefaultCoverArtUrl))
            return ApiProblemDetails.Invalid("defaultCoverArtUrl", CoverUrlAttribute.Message);
        if (!CoverFetchPolicy.IsAcceptableCoverUrl(request.Edition.CoverUrl))
            return ApiProblemDetails.Invalid("edition.coverUrl", CoverUrlAttribute.Message);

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
                synopsis is null ? SynopsisSource.None : work.SynopsisSource ?? SynopsisSource.Manual);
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
            []), ct);

        return Results.Created($"/books/{bookId}", new CreateBookResponse(
            bookId, await ResolveWishlistMessageAsync(dispatcher, loggerFactory, edition.Isbn, ct)));
    }

    internal static async Task<IResult> AddCopyAsync(
        int editionId,
        AddCopyRequest? request,
        IDispatcher dispatcher,
        CancellationToken ct)
    {
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        var copyId = await dispatcher.Send(
            new AddCopyToEdition(editionId, request.Condition, request.DateAcquired, request.Notes, request.Label), ct);
        return Results.Created($"/editions/{editionId}", new AddCopyResponse(copyId));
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
    BookCondition CopyCondition,
    SeriesRequest? Series);

/// <summary>The one Work of a single-work book; a blank title falls back to the
/// book's. A blank synopsis means none; otherwise the source defaults to Manual.</summary>
public sealed record SingleWorkRequest(
    string? Title,
    string? Subtitle,
    string? FirstPublished,
    IReadOnlyList<string>? Authors,
    IReadOnlyList<ContributorInput>? Contributors,
    IReadOnlyList<int>? GenreIds,
    string? Synopsis,
    SynopsisSource? SynopsisSource);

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
    BookFormat Format,
    int? EditionNumber,
    string? DatePrinted,
    string? Publisher,
    string? CoverUrl);

public sealed record SeriesRequest(int? SeriesId, string? Name, string? OrderLabel);

public sealed record CreateBookResponse(int BookId, string? WishlistMessage);

public sealed record AddCopyRequest(BookCondition Condition, DateTime? DateAcquired, string? Notes, string? Label);

public sealed record AddCopyResponse(int CopyId);
