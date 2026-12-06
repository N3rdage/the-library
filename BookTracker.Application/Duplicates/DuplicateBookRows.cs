using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Duplicates;

/// <summary>A book as the duplicate report and the book-pair outcomes need it:
/// the displayed scalars, its editions with their owned copy labels, and the
/// first author and work ids the detection groups on.</summary>
internal sealed class DuplicateBookRow
{
    public required int Id { get; init; }
    public required string Title { get; init; }
    public required DateTime DateAdded { get; init; }
    public required int EditionCount { get; init; }
    public required int CopyCount { get; init; }
    public required List<int> WorkIds { get; init; }
    public required List<DuplicateEditionRow> Editions { get; init; }
    public required int? FirstAuthorId { get; init; }
    public required string? FirstAuthorName { get; init; }

    public DuplicateBookView ToView() =>
        new(Id, Title, FirstAuthorName, EditionCount, CopyCount, DateAdded, Editions.Select(e => e.ToView()).ToList());
}

internal sealed class DuplicateEditionRow
{
    public required int Id { get; init; }
    public required string? Isbn { get; init; }
    public required BookFormat Format { get; init; }
    public required int? PublisherId { get; init; }
    public required string? PublisherName { get; init; }
    public required DateOnly? DatePrinted { get; init; }
    public required DatePrecision DatePrintedPrecision { get; init; }
    public required int? EditionNumber { get; init; }
    public required List<string?> CopyLabels { get; init; }

    public DuplicateBookEdition ToView() =>
        new(Id, Isbn, Format, PublisherId, PublisherName, DatePrinted, DatePrintedPrecision, EditionNumber, CopyLabels);
}

internal static class DuplicateBookRows
{
    // AsSplitQuery: the projection touches Editions, Editions.Copies,
    // Works, and Works.WorkAuthors — four collection navigations. Without
    // splitting, EF SingleQuery cartesian-joins them and the row count
    // explodes (the warning logged in App Insights trace 3.a).
    public static Task<List<DuplicateBookRow>> ProjectAsync(IQueryable<Book> books, CancellationToken ct) =>
        books
            .AsNoTracking()
            .AsSplitQuery()
            .Select(b => new DuplicateBookRow
            {
                Id = b.Id,
                Title = b.Title,
                DateAdded = b.DateAdded,
                EditionCount = b.Editions.Count,
                CopyCount = b.Editions.SelectMany(e => e.Copies).Count(),
                WorkIds = b.Works.Select(w => w.Id).ToList(),
                Editions = b.Editions
                    .OrderBy(e => e.Id)
                    .Select(e => new DuplicateEditionRow
                    {
                        Id = e.Id,
                        Isbn = e.Isbn,
                        Format = e.Format,
                        PublisherId = e.PublisherId,
                        PublisherName = e.Publisher != null ? e.Publisher.Name : null,
                        DatePrinted = e.DatePrinted,
                        DatePrintedPrecision = e.DatePrintedPrecision,
                        EditionNumber = e.EditionNumber,
                        CopyLabels = e.Copies
                            .Where(c => c.Disposition == CopyDisposition.Owned)
                            .OrderBy(c => c.Id)
                            .Select(c => c.Label)
                            .ToList()
                    })
                    .ToList(),
                FirstAuthorId = b.Works
                    .SelectMany(w => w.WorkAuthors.Where(wa => wa.Role == AuthorRole.Author).OrderBy(wa => wa.Order).Select(wa => (int?)wa.AuthorId))
                    .FirstOrDefault(),
                FirstAuthorName = b.Works
                    .SelectMany(w => w.WorkAuthors.Where(wa => wa.Role == AuthorRole.Author).OrderBy(wa => wa.Order).Select(wa => wa.Author.Name))
                    .FirstOrDefault()
            })
            .ToListAsync(ct);
}
