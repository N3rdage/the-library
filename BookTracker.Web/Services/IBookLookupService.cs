using BookTracker.Shared.Online;

namespace BookTracker.Web.Services;

public interface IBookLookupService
{
    Task<BookLookupResult?> LookupByIsbnAsync(string isbn, CancellationToken ct);

    // Used for pre-ISBN books (pre-1974). Returns Open Library candidates so
    // the user can pick the right book visually: the editions of the best
    // fitting few works, then the remaining works. Title and author are both
    // optional but at least one must be non-empty. Hints (what a photo said)
    // choose which editions of each work are kept; without them the query's
    // title and author do.
    Task<IReadOnlyList<BookSearchCandidate>> SearchByTitleAuthorAsync(
        string? title, string? author, CancellationToken ct, BookCandidateHints? hints = null);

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
