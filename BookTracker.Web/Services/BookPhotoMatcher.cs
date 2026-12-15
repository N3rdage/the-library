using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services;

/// <summary>
/// What a photo found: the model's reading, then either the owned edition, the
/// provider's ISBN match, or the title/author search results. <see cref="Hints"/>
/// is set when a search ran; <see cref="Results"/> are in the provider's order and
/// <see cref="Candidates"/> are the same ranked by the hints. <see cref="AnsweredCatalogues"/> and
/// <see cref="FailedCatalogues"/> name the catalogues the search asked by whether they answered.
/// </summary>
public sealed record BookPhotoMatch(
    BookPhotoReading Reading,
    ExistingBookMatch? Existing,
    BookLookupResult? IsbnMatch,
    IReadOnlyList<BookSearchCandidate> Results,
    BookCandidateHints? Hints,
    IReadOnlyList<string>? AnsweredCatalogues = null,
    IReadOnlyList<string>? FailedCatalogues = null)
{
    public IReadOnlyList<BookSearchCandidate> Candidates =>
        Hints is null ? [] : BookCandidateRanker.Rank(Results, Hints);
}

/// <summary>
/// Reads photos of a book with an AI provider and finds the books the reading
/// points at: the ISBN through the normal lookup, else a title/author search.
/// Nothing is saved. Shared by the Add page's view model and
/// <c>POST /api/lookups/photo</c>.
/// </summary>
public class BookPhotoMatcher(
    IBookLookupService lookup,
    IDispatcher dispatcher,
    AIProviderFactory aiFactory,
    ILogger<BookPhotoMatcher> logger)
{
    /// <summary>Most photos one reading takes; a cover plus a title page or two covers the common cases
    /// without making the request large.</summary>
    public const int MaxPhotos = 4;

    /// <summary>The least confidence at which a field the model read is used.</summary>
    public const double MinConfidence = 0.5;

    private static readonly (string Stem, string Genre)[] ReferenceGenres =
    [
        ("dictionar", "Dictionaries"),
        ("encyclop", "Encyclopedias"),
        ("atlas", "Atlases"),
        ("field guide", "Field Guides"),
        ("style guide", "Style Guides"),
        ("travel guide", "Travel Guides"),
    ];

    /// <summary>True when at least one AI provider is configured, so a photo can be read.</summary>
    public bool IsAvailable => aiFactory.AvailableProviders.Count > 0;

    /// <summary>Reads the photos in one request; null when nothing could be read from them.</summary>
    public async Task<BookPhotoMatch?> MatchAsync(IReadOnlyList<byte[]> photos, CancellationToken ct)
    {
        var reading = await ReadAsync(photos, ct);
        if (reading is null) return null;

        // The ISBN is a model's reading with no check digit, so it only counts
        // when the normal lookup finds a book for it.
        if (Text(reading.Isbn) is { } isbn)
        {
            try
            {
                var existing = await dispatcher.Query(new FindEditionByIsbn(isbn), ct);
                if (existing is not null) return new BookPhotoMatch(reading, existing, null, [], null);

                var isbnMatch = await lookup.LookupByIsbnAsync(isbn, ct);
                if (isbnMatch is not null) return new BookPhotoMatch(reading, null, isbnMatch, [], null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Looking up the ISBN read from a photo failed.");
            }
        }

        var title = Text(reading.Title);
        // A title page with no author, such as an edited selection, names the editor,
        // who is then the best name to search on.
        var credited = reading.Contributors
            .Where(c => c.Confidence >= MinConfidence && !string.IsNullOrWhiteSpace(c.Name))
            .ToList();
        var author = (credited.FirstOrDefault(c => c.Role == AuthorRole.Author)
            ?? credited.FirstOrDefault(c => c.Role == AuthorRole.Editor))?.Name.Trim();
        if (title is null && author is null) return new BookPhotoMatch(reading, null, null, [], null);

        try
        {
            var hints = new BookCandidateHints(
                title, author, Text(reading.Publisher), Confident(reading.Year), Confident(reading.EditionNumber),
                Subtitle: Text(reading.Subtitle),
                Contributors: credited.Select(c => c.Name.Trim()).Distinct().ToList());
            var search = await lookup.SearchEditionsAsync(title, author, hints, ct);
            return new BookPhotoMatch(reading, null, null, search.Candidates, hints, search.AnsweredCatalogues, search.FailedCatalogues);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Searching for the book read from a photo failed.");
            return new BookPhotoMatch(reading, null, null, [], null);
        }
    }

    private async Task<BookPhotoReading?> ReadAsync(IReadOnlyList<byte[]> photos, CancellationToken ct)
    {
        // The Add page has no provider toggle, so when the default provider is not
        // configured (an Anthropic default with only Azure OpenAI set up), use one that is.
        var available = aiFactory.AvailableProviders;
        if (available.Count > 0 && !available.Contains(aiFactory.ActiveProvider))
        {
            aiFactory.SwitchProvider(available[0]);
        }

        try
        {
            var base64 = photos.Select(Convert.ToBase64String).ToList();
            return await aiFactory.GetService().ReadBookFromImagesAsync(base64, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Reading a book from a photo failed.");
            return null;
        }
    }

    /// <summary>Name of the Reference genre for the kind of reference work the model named.</summary>
    public static string ReferenceGenreFor(string? kind)
    {
        var match = kind is null
            ? default
            : ReferenceGenres.FirstOrDefault(g => kind.Contains(g.Stem, StringComparison.OrdinalIgnoreCase));
        return match.Genre ?? "Reference";
    }

    public static int? Confident(PhotoField<int>? field) =>
        field is { Confidence: >= MinConfidence } ? field.Value : null;

    public static string? Text(PhotoField<string>? field) =>
        field is { Confidence: >= MinConfidence } && !string.IsNullOrWhiteSpace(field.Value) ? field.Value.Trim() : null;
}
