using BookTracker.Data.Models;

namespace BookTracker.Web.Services;

// One row in the title/author search results on the Add Book page (the
// search panel and the photo match list). A candidate is an Open Library
// work, or one printing (an edition candidate, EditionKey set) from Open
// Library, Google Books or Trove; Source names the catalogue it came from.
// A work candidate carries what the work's search row lists about its
// editions (publishers, the span of publication years, the count) for a
// human to tell look-alikes apart before taking one; an edition candidate
// carries its own publisher, year, format and edition statement so a
// photo's details can be matched against a printing.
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
    int? LatestEditionYear = null,
    string? EditionKey = null,
    string? Format = null,
    string? EditionStatement = null,
    int? EditionNumber = null,
    string? Isbn = null,
    string Source = BookSearchCandidate.OpenLibrarySource)
{
    public const string OpenLibrarySource = "Open Library";
    public const string GoogleBooksSource = "Google Books";
    public const string TroveSource = "Trove";

    public bool IsEdition => EditionKey is not null;

    // Format is the catalogue's free text; this is the same text as one of ours.
    public BookFormat? NormalizedFormat => BookFormatNormalizer.Normalize(Format, null);
}
