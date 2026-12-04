using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Genres;
using BookTracker.Data.Models;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace BookTracker.Web.Api;

// The Add page's lookups for the Vue front end: what BookAddViewModel's ISBN
// lookup, title/author search and series suggestion do server-side.
public static class LookupEndpoints
{
    public static IEndpointRouteBuilder MapLookupEndpoints(this IEndpointRouteBuilder app)
    {
        var lookups = app.MapGroup("/lookups");
        lookups.MapGet("/isbn/{isbn}", LookupIsbnAsync)
            .RequireRateLimiting(OnlineEndpoints.RateLimitPolicy)
            .WithName("LookupIsbn")
            .Produces<IsbnLookupResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        lookups.MapGet("/search", SearchAsync)
            .RequireRateLimiting(OnlineEndpoints.RateLimitPolicy)
            .WithName("SearchEditionCandidates")
            .Produces<IReadOnlyList<BookSearchCandidate>>()
            .ProducesValidationProblem();
        lookups.MapGet("/series-suggestion", SuggestSeriesAsync)
            .WithName("SuggestSeries")
            .Produces<SeriesMatch>()
            .Produces(StatusCodes.Status204NoContent);
        // Form binding adds antiforgery metadata, which UseAntiforgery would
        // enforce with a token the Vue client never has. The /api group's
        // Sec-Fetch-Site and X-Requested-With filter (ApiGroup) is the
        // cross-site defence for every /api write (ADR section 4).
        lookups.MapPost("/photo", ReadPhotoAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(MaxPhotoRequestBytes))
            .Accepts<PhotoLookupForm>("multipart/form-data")
            .RequireRateLimiting(OnlineEndpoints.RateLimitPolicy)
            .WithName("LookupPhoto")
            .Produces<PhotoLookupResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        lookups.MapPost("/photo/rank", RankPhotoCandidates)
            .WithName("RankPhotoCandidates")
            .Produces<IReadOnlyList<BookSearchCandidate>>()
            .ProducesValidationProblem();
        return app;
    }

    // The client resizes each photo to a JPEG no more than 1600 px on a side;
    // Add.razor allows 4 MiB a photo.
    internal const long MaxPhotoBytes = 4 * 1024 * 1024;
    internal const long MaxPhotoRequestBytes = BookPhotoMatcher.MaxPhotos * MaxPhotoBytes + 1024 * 1024;
    internal const int MaxRankCandidates = 100;
    private const string JpegContentType = "image/jpeg";

    internal static async Task<IResult> LookupIsbnAsync(
        string isbn,
        IDispatcher dispatcher,
        IBookLookupService lookup,
        SeriesMatchService seriesMatch,
        CancellationToken ct)
    {
        var clean = new string(isbn.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (clean.Length is not (10 or 13))
            return ApiProblemDetails.Invalid("isbn", "An ISBN has 10 or 13 characters once spaces and hyphens are removed.");

        var existing = await dispatcher.Query(new FindEditionByIsbn(clean), ct);
        if (existing is not null)
            return Results.Ok(new IsbnLookupResponse(existing, null, null, []));

        var result = await lookup.LookupByIsbnAsync(clean, ct);
        if (result is null)
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found",
                detail: $"No match found for ISBN {isbn}.");

        return Results.Ok(new IsbnLookupResponse(
            null,
            result,
            await seriesMatch.FindMatchAsync(result),
            await dispatcher.Query(new MatchGenres(result.GenreCandidates), ct)));
    }

    internal static async Task<IResult> SearchAsync(
        string? title,
        string? author,
        IBookLookupService lookup,
        CancellationToken ct)
    {
        var t = title?.Trim();
        var a = author?.Trim();
        if (string.IsNullOrEmpty(t) && string.IsNullOrEmpty(a))
            return ApiProblemDetails.Invalid("title", "Enter a title or author to search.");

        return Results.Ok(await lookup.SearchEditionCandidatesAsync(t, a, hints: null, ct));
    }

    // 204 rather than a null body: "no suggestion" is a normal answer, and a
    // typed client then never has to model a JSON null.
    internal static async Task<IResult> SuggestSeriesAsync(
        string? title,
        string? author,
        SeriesMatchService seriesMatch)
    {
        var match = await seriesMatch.FindMatchAsync(title, author);
        return match is null ? Results.NoContent() : Results.Ok(match);
    }

    internal static async Task<IResult> ReadPhotoAsync(
        HttpRequest request,
        [FromServices] BookPhotoMatcher matcher,
        [FromServices] IDispatcher dispatcher,
        CancellationToken ct)
    {
        if (!matcher.IsAvailable)
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Photo reading is not available",
                detail: "No AI provider is configured to read photos.");

        var (form, formProblem) = await ApiProblemDetails.ReadFormAsync(request, ct);
        if (formProblem is not null) return formProblem;
        var photos = form!.Files.GetFiles("photos");

        if (photos.Count is 0 or > BookPhotoMatcher.MaxPhotos)
            return ApiProblemDetails.Invalid("photos", $"Send 1 to {BookPhotoMatcher.MaxPhotos} photos.");
        if (photos.Any(p => !string.Equals(p.ContentType, JpegContentType, StringComparison.OrdinalIgnoreCase)))
            return ApiProblemDetails.Invalid("photos", "Photos must be JPEG images.");
        if (photos.Any(p => p.Length > MaxPhotoBytes))
            return ApiProblemDetails.Invalid("photos", $"Each photo must be at most {MaxPhotoBytes / (1024 * 1024)} MiB.");

        var bytes = new List<byte[]>(photos.Count);
        foreach (var photo in photos)
        {
            await using var stream = photo.OpenReadStream();
            using var buffer = new MemoryStream((int)photo.Length);
            await stream.CopyToAsync(buffer, ct);
            bytes.Add(buffer.ToArray());
        }

        if (bytes.Any(b => b.Length < 3 || b[0] != 0xFF || b[1] != 0xD8 || b[2] != 0xFF))
            return ApiProblemDetails.Invalid("photos", "Photos must be JPEG images.");

        var match = await matcher.MatchAsync(bytes, ct);
        if (match is null)
            return Results.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Unreadable photo",
                detail: "Couldn't read a book from that photo. Try another one, or fill the form in by hand.");

        var candidates = match.Candidates;
        var reading = PhotoReadingResponse.From(match.Reading);
        return Results.Ok(new PhotoLookupResponse(
            match.Existing,
            match.IsbnMatch,
            candidates,
            match.Hints,
            AsksYear: candidates.Count > 0 && match.Hints is { Year: null },
            AsksFormat: candidates.Count > 0,
            reading,
            match.IsbnMatch is null ? [] : await dispatcher.Query(new MatchGenres(match.IsbnMatch.GenreCandidates), ct),
            reading.GenreHint is null ? [] : await dispatcher.Query(new MatchGenres([reading.GenreHint]), ct)));
    }

    // The ranking is the server's alone, so the client sends the candidates
    // back with the year and format the user answered instead of porting it.
    internal static IResult RankPhotoCandidates(RankPhotoCandidatesRequest request)
    {
        if (request.Hints is null)
            return ApiProblemDetails.Invalid("hints", "The ranking hints are required.");
        if (request.Candidates is null)
            return ApiProblemDetails.Invalid("candidates", "The candidates are required.");
        if (request.Candidates.Count > MaxRankCandidates)
            return ApiProblemDetails.Invalid("candidates", $"Send at most {MaxRankCandidates} candidates.");

        return Results.Ok(BookCandidateRanker.Rank(request.Candidates, request.Hints));
    }
}

/// <summary><see cref="MatchedGenreIds"/> are the genres the match's subjects fit,
/// parents included; empty when the book is already owned or nothing fit.</summary>
public sealed record IsbnLookupResponse(
    ExistingBookMatch? Existing,
    BookLookupResult? Match,
    SeriesMatch? SeriesSuggestion,
    IReadOnlyList<int> MatchedGenreIds);

/// <summary>
/// What a photo found. At most one of <see cref="Existing"/> and
/// <see cref="IsbnMatch"/> is set; otherwise <see cref="Candidates"/> are the
/// title/author search results ranked by <see cref="Hints"/>, which the client
/// sends back to <c>photo/rank</c> with the year and format it asked for.
/// <see cref="IsbnMatchGenreIds"/> are the genres the ISBN match's subjects fit and
/// <see cref="ReferenceGenreIds"/> the genres a reference work's hint fits, each with
/// parents included.
/// </summary>
/// <summary>The multipart body of a photo lookup, for the API document only: the
/// handler reads the form itself, after the cross-site filter.</summary>
public sealed record PhotoLookupForm(IFormFileCollection Photos);

public sealed record PhotoLookupResponse(
    ExistingBookMatch? Existing,
    BookLookupResult? IsbnMatch,
    IReadOnlyList<BookSearchCandidate> Candidates,
    BookCandidateHints? Hints,
    bool AsksYear,
    bool AsksFormat,
    PhotoReadingResponse Reading,
    IReadOnlyList<int> IsbnMatchGenreIds,
    IReadOnlyList<int> ReferenceGenreIds);

/// <summary>What the model read from the photos, for filling the form on "None of these".
/// Only fields it was confident of are set.</summary>
public sealed record PhotoReadingResponse(
    string? Title,
    string? Subtitle,
    string? Isbn,
    string? Publisher,
    int? Year,
    int? EditionNumber,
    IReadOnlyList<string> Authors,
    IReadOnlyList<PhotoContributorResponse> Contributors,
    bool IsReferenceWork,
    string? GenreHint)
{
    internal static PhotoReadingResponse From(BookPhotoReading reading)
    {
        var credited = reading.Contributors.Where(c => c.Confidence >= BookPhotoMatcher.MinConfidence).ToList();
        var isReference = reading.ReferenceWork.IsReferenceWork;
        return new PhotoReadingResponse(
            BookPhotoMatcher.Text(reading.Title),
            BookPhotoMatcher.Text(reading.Subtitle),
            BookPhotoMatcher.Text(reading.Isbn),
            BookPhotoMatcher.Text(reading.Publisher),
            BookPhotoMatcher.Confident(reading.Year),
            BookPhotoMatcher.Confident(reading.EditionNumber),
            credited.Where(c => c.Role == AuthorRole.Author).Select(c => c.Name).ToList(),
            credited.Where(c => c.Role != AuthorRole.Author).Select(c => new PhotoContributorResponse(c.Name, c.Role)).ToList(),
            isReference,
            isReference ? BookPhotoMatcher.ReferenceGenreFor(reading.ReferenceWork.Kind) : null);
    }
}

public sealed record PhotoContributorResponse(string Name, AuthorRole Role);

public sealed record RankPhotoCandidatesRequest(
    IReadOnlyList<BookSearchCandidate>? Candidates,
    BookCandidateHints? Hints);
