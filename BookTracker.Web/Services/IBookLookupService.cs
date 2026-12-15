using BookTracker.Shared.Online;

namespace BookTracker.Web.Services;

public interface IBookLookupService
{
    Task<BookLookupResult?> LookupByIsbnAsync(string isbn, CancellationToken ct);

    // Up to ~10 work-level candidates from Open Library in one request, for
    // callers that need a work (the wishlist search, the cover tidy-up).
    // Title and author are both optional but at least one must be non-empty.
    Task<IReadOnlyList<BookSearchCandidate>> SearchByTitleAuthorAsync(
        string? title, string? author, CancellationToken ct);

    // Add book's search, for pre-ISBN books (pre-1974) where the printing
    // matters: asks Open Library (the editions of the best fitting few works,
    // then the remaining works, in at most 1 + BookLookupService.EditionWorksCap
    // requests), Google Books and, when a key is configured, Trove, in
    // parallel. Duplicates of one edition (same ISBN, or same title, publisher
    // and year) are dropped, keeping Open Library's, and the rest are ranked
    // by the hints (what a photo said; without them the query's title and
    // author). A catalogue that fails adds nothing and the others still show.
    Task<IReadOnlyList<BookSearchCandidate>> SearchEditionCandidatesAsync(
        string? title, string? author, BookCandidateHints? hints, CancellationToken ct);

    // The same search, also naming the catalogues that did not answer (after
    // one retry of a timeout, 5xx, 429 or network error), so a caller can tell
    // "found nothing" from "could not ask".
    Task<EditionSearchResult> SearchEditionsAsync(
        string? title, string? author, BookCandidateHints? hints, CancellationToken ct);

    // Bookshelf's "Missing only": up to 100 of an author's works from Open
    // Library, most editions first. OwnedBookId is always null here; the
    // endpoint fills it from the library. Empty on a blank author or a
    // provider failure.
    Task<IReadOnlyList<OnlineAuthorWork>> GetAuthorWorksAsync(string author, CancellationToken ct);

    // Bookshelf's other editions of a work: up to 50 editions of an Open
    // Library work (key of the form /works/OL…W). OwnedBookId is always null
    // here; the endpoint fills it from the library. Empty on a malformed key
    // (no request is made) or a provider failure.
    Task<IReadOnlyList<OnlineEdition>> GetWorkEditionsAsync(string workKey, CancellationToken ct);
}

/// <summary><see cref="Candidates"/> are what the catalogues that answered found, ranked.
/// <see cref="AnsweredCatalogues"/> and <see cref="FailedCatalogues"/> name the catalogues
/// that were asked (spelled as <c>BookSearchCandidate.Source</c> is) by whether they answered;
/// one that was not asked, such as Trove without a key, is in neither.</summary>
public sealed record EditionSearchResult(
    IReadOnlyList<BookSearchCandidate> Candidates,
    IReadOnlyList<string> AnsweredCatalogues,
    IReadOnlyList<string> FailedCatalogues);
