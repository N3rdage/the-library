using BookTracker.Application.Books;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services;

public interface IAIAssistantService
{
    /// <summary>
    /// Suggests genres for a book from the preset taxonomy.
    /// Returns genre names that match entries in the Genres table.
    /// </summary>
    Task<GenreSuggestionResult> SuggestGenresAsync(string title, string author, string? subtitle, IReadOnlyList<string> currentGenres, CancellationToken ct = default);

    /// <summary>
    /// Suggests genres for one library book from the facts the library holds
    /// (title, subtitle, author, current genres, synopsis, first-published
    /// year, series) as data, not instructions. The prompt forbids guessing
    /// from the author, title or series: when the book is not known and the
    /// facts do not settle it, the suggestion is empty.
    /// </summary>
    Task<GenreSuggestionResult> SuggestBookGenresAsync(BookGenresSuggestBook book, CancellationToken ct = default);

    /// <summary>
    /// Analyses uncategorised books and suggests series/collection groupings.
    /// </summary>
    Task<CollectionSuggestionResult> SuggestCollectionsAsync(CancellationToken ct = default);

    /// <summary>
    /// Suggests books to look for based on incomplete series, reading preferences, and library patterns.
    /// </summary>
    Task<ShoppingSuggestionResult> SuggestShoppingListAsync(CancellationToken ct = default);

    /// <summary>
    /// Assesses whether a specific book or author would be a good fit for the reader
    /// based on their library, tastes, and reading patterns. Uses the deep model (Opus).
    /// </summary>
    Task<BookAdvisorResult> AssessBookAsync(string query, CancellationToken ct = default);

    /// <summary>
    /// Extracts an ISBN number from a photo using vision OCR.
    /// Returns the extracted ISBN or null if not found.
    /// </summary>
    Task<string?> ExtractIsbnFromImageAsync(string base64Jpeg, CancellationToken ct = default);

    /// <summary>
    /// Reads a book's metadata from one or more photos of the same book (cover,
    /// title page, copyright page), sent in a single request, with a confidence per
    /// field. Returns null when the model cannot read a book from the images or its
    /// answer is unusable.
    /// </summary>
    Task<BookPhotoReading?> ReadBookFromImagesAsync(IReadOnlyList<string> base64Jpegs, CancellationToken ct = default);

    /// <summary>
    /// Reads the titles printed on photos of a book's contents page, in page order,
    /// in a single request. Returns null when the model cannot read a list from the
    /// images or its answer is unusable.
    /// </summary>
    Task<ContentsPageReading?> ReadContentsFromImagesAsync(IReadOnlyList<string> base64Jpegs, CancellationToken ct = default);

    /// <summary>
    /// Judges whether a cover image is a real cover of the named book. The title
    /// and author are data to judge the image against, not instructions. Returns
    /// null when the model's answer is unusable.
    /// </summary>
    Task<CoverCheckResult?> CheckCoverImageAsync(string base64Jpeg, string title, string author, CancellationToken ct = default);

    /// <summary>
    /// Lightly edits a catalogue synopsis into a short, clean, spoiler-free one:
    /// keeps the source's facts, drops puffery, review quotes and markup, adds
    /// nothing. The title, author and text are data, not instructions. Returns
    /// null when the model's answer is unusable.
    /// </summary>
    Task<SynopsisTidyResult?> TidySynopsisAsync(string title, string author, string synopsis, CancellationToken ct = default);

    /// <summary>
    /// Writes a short (2 to 4 sentence), plain, spoiler-free synopsis of a work
    /// with none, from the model's own knowledge and the facts the library
    /// holds (title, subtitle, authors, first-published year, series, genres),
    /// or says it does not know the work, which the prompt prefers to a guess.
    /// The facts are data, not instructions. No web search or tools. Returns
    /// null when the model's answer is unusable.
    /// </summary>
    Task<SynopsisSuggestResult?> SuggestSynopsisAsync(SynopsisSuggestWork work, CancellationToken ct = default);

    /// <summary>
    /// Writes a short, plain, spoiler-free synopsis of a book with none that
    /// says what is particular about the book as an object or collection (what
    /// it gathers, why this edition or omnibus), not the story, from the
    /// model's own knowledge and the facts the library holds (title, works with
    /// their authors and years, series, publishers, formats), or says it does
    /// not know the book, which the prompt prefers to a guess. The facts are
    /// data, not instructions. No web search or tools. Returns null when the
    /// model's answer is unusable.
    /// </summary>
    Task<SynopsisSuggestResult?> SuggestBookSynopsisAsync(BookSynopsisSuggestBook book, CancellationToken ct = default);

    /// <summary>
    /// Says which of the given books are, from the model's own knowledge,
    /// probably a collection of separate works (a short-story collection,
    /// anthology, omnibus, collected poems or essays). It flags only: it never
    /// names or counts the works, and leaves out a book it does not know. The
    /// books' facts are data, not instructions. Returns the ids flagged, or
    /// null when the model's answer is unusable.
    /// </summary>
    Task<IReadOnlyList<int>?> FindProbableCollectionsAsync(IReadOnlyList<CollectionFlagBook> books, CancellationToken ct = default);

    /// <summary>Number of API calls made in this service instance's lifetime.</summary>
    int CallCount { get; }
}

/// <summary>The model's verdict on a cover image: whether it is a cover of the book, how sure (0 to 100), and why.</summary>
public record CoverCheckResult(bool IsThisBook, int Confidence, string Reason);

/// <summary>The model's answer to a synopsis tidy-up: either the text is fine
/// as it is (<see cref="Synopsis"/> null), or the tidied text, with a short
/// reason either way.</summary>
public record SynopsisTidyResult(bool IsFine, string? Synopsis, string Reason);

/// <summary>The model's answer to a missing-synopsis suggestion: either it does
/// not know the work (<see cref="Synopsis"/> null), or the synopsis it
/// wrote.</summary>
public record SynopsisSuggestResult(bool IsKnown, string? Synopsis);

/// <summary>A value read from a photo and how sure the model is of it (0.0 to 1.0).</summary>
public record PhotoField<T>(T Value, double Confidence);

/// <summary>A credited person read from a photo, with the role the model judged they hold.</summary>
public record PhotoContributor(string Name, AuthorRole Role, double Confidence);

/// <summary>
/// Whether the photographed book looks like a reference work (dictionary,
/// encyclopaedia, atlas, field guide, ...). <paramref name="Kind"/> names the
/// type when the model gave one.
/// </summary>
public record ReferenceWorkHint(bool IsReferenceWork, string? Kind, double Confidence);

/// <summary>
/// What the model read from a cover or title page photo. A field the image does
/// not show is null; <see cref="Contributors"/> is empty when none are credited.
/// </summary>
public record BookPhotoReading(
    PhotoField<string>? Title,
    PhotoField<string>? Subtitle,
    IReadOnlyList<PhotoContributor> Contributors,
    PhotoField<string>? Publisher,
    PhotoField<int>? Year,
    PhotoField<int>? EditionNumber,
    PhotoField<string>? Isbn,
    ReferenceWorkHint ReferenceWork);

/// <summary>
/// One line of a contents page: the title as printed, the author only when the page
/// prints one beside it, and whether the line could not be read (the title is then
/// whatever part was legible).
/// </summary>
public record ContentsPageLine(string Title, string? Author, bool Unreadable);

/// <summary>
/// What the model read from a contents page photo. <see cref="LooksLikeChapters"/> is
/// set when the list reads as the chapters of one story rather than separate works.
/// </summary>
public record ContentsPageReading(bool LooksLikeChapters, IReadOnlyList<ContentsPageLine> Lines);

public record GenreSuggestionResult(
    IReadOnlyList<string> SuggestedGenres,
    string Reasoning);

public record CollectionSuggestionResult(
    IReadOnlyList<CollectionGrouping> Groupings,
    string Summary);

public record CollectionGrouping(
    string SuggestedName,
    string Type,
    string Reasoning,
    IReadOnlyList<string> BookTitles);

public record ShoppingSuggestionResult(
    IReadOnlyList<BookRecommendation> Recommendations,
    string Summary);

public record BookRecommendation(
    string Title,
    string Author,
    string Reasoning,
    string? SeriesContext);

public record BookAdvisorResult(
    string Verdict,
    int SuitabilityScore,
    string Analysis,
    IReadOnlyList<string> Pros,
    IReadOnlyList<string> Cons,
    IReadOnlyList<string> SimilarInLibrary);
