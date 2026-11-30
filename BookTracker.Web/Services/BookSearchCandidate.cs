namespace BookTracker.Web.Services;

// One row in the title/author search results on the Add Book page (the
// search panel and the photo match list). A candidate is an Open Library
// work, not an edition, so it carries what the work's search row lists
// about its editions (publishers, the span of publication years, the
// count) for a human to tell look-alikes apart before taking one.
// Pre-1974 books predate ISBN, so this is often all there is to go on.
// OpenLibraryUrl is the "show all editions" escape hatch when the user
// isn't sure which printing they're holding.
public record BookSearchCandidate(
    string WorkKey,
    string? Title,
    string? Author,
    int? FirstPublishYear,
    int? EditionCount,
    string? CoverUrl,
    string? OpenLibraryUrl,
    string? Subtitle = null,
    IReadOnlyList<string>? Publishers = null,
    int? EarliestEditionYear = null,
    int? LatestEditionYear = null);
