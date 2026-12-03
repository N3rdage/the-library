namespace BookTracker.Web.Api.Documented;

// OpenAPI-only mirror of BookTracker.Shared.Catalog's wire records. The
// OpenAPI schema generator cannot describe CatalogSnapshot itself: its
// `DateTime LatestUpdatedAt = default` constructor default makes System.Text.Json's
// schema exporter throw. These records are never serialised or constructed at
// runtime; they exist so GET /api/catalog-snapshot is typed in the document.
// CatalogSnapshotDocumentTests pins them to the Shared records, member by member.
public record CatalogSnapshot(
    string Version,
    DateTime SyncedAt,
    IReadOnlyList<BookSnapshot> Books,
    IReadOnlyList<AuthorSnapshot> Authors,
    IReadOnlyList<SeriesSnapshot> Series,
    DateTime LatestUpdatedAt,
    IReadOnlyList<int>? DeletedIds);

public record BookSnapshot(
    int Id,
    string Title,
    string PrimaryAuthor,
    IReadOnlyList<AuthorContribution> AllAuthors,
    string Status,
    int Rating,
    IReadOnlyList<string> Isbns,
    int? SeriesId,
    int? SeriesOrder,
    string? CoverUrl,
    IReadOnlyList<EditionSnapshot>? Editions,
    IReadOnlyList<WorkSnapshot>? Works,
    string? SeriesOrderDisplay);

public record EditionSnapshot(int Id, string? Isbn, string Format, string? CoverUrl, int? EditionNumber);

public record WorkSnapshot(
    int Id,
    string Title,
    string PrimaryAuthor,
    IReadOnlyList<AuthorContribution>? Contributors,
    int Order);

public record AuthorContribution(string Name, string Role);

public record AuthorSnapshot(int Id, string Name, int CanonicalId, int BookCount);

public record SeriesSnapshot(int Id, string Name, string Type, int? ExpectedCount);
