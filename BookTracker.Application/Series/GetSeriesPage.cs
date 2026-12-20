using BookTracker.Data;
using BookTracker.Data.Models;
using BookTracker.Shared.Catalog;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Series;

// Read-model for the series reading page: the series' header facts (what it
// holds, what it is missing, who wrote and published it, the years it spans)
// and its books in reading order with their covers. Null when the series is
// gone.
public sealed record GetSeriesPage(int SeriesId) : IQuery<SeriesPage?>;

// MissingOrders are the numbered slots 1..ExpectedCount no book fills
// (SeriesSlots), empty when there is no expected count. Publisher is set only
// when every edition that names a publisher names the same one. TopPeople are
// up to three Author-role names by the number of the series' books they wrote.
public record SeriesPage(
    int Id,
    string Name,
    string? Author,
    SeriesType Type,
    int? ExpectedCount,
    string? Description,
    int OwnedCount,
    IReadOnlyList<int> MissingOrders,
    string? Publisher,
    int? FirstYear,
    int? LastYear,
    IReadOnlyList<SeriesPagePerson> TopPeople,
    IReadOnlyList<SeriesPageBook> Books);

public record SeriesPagePerson(string Name, int BookCount);

// Subtitle is the Work's only for a single-Work book. CoverUrl is the book's
// cover, as the library list shows it. Year is the first-published year of the
// book's first Work, the first "First published" date the book detail shows.
// Illustrators are the distinct Illustrator-role names across the book's Works,
// in Work order then credit order, empty when none.
public record SeriesPageBook(
    int Id,
    string Title,
    string? Subtitle,
    string Author,
    int? SeriesOrder,
    string? SeriesOrderDisplay,
    string? CoverUrl,
    int? Year,
    IReadOnlyList<BookFormat> Formats,
    IReadOnlyList<string> Illustrators);

public sealed class GetSeriesPageHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetSeriesPage, SeriesPage?>
{
    private const int TopPeopleCount = 3;

    public async Task<SeriesPage?> HandleAsync(GetSeriesPage query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var series = await db.Series
            .AsNoTracking()
            .Where(s => s.Id == query.SeriesId)
            .Select(s => new
            {
                s.Id,
                s.Name,
                s.Author,
                s.Type,
                s.ExpectedCount,
                s.Description,
                Books = s.Books
                    .Select(b => new
                    {
                        b.Id,
                        b.Title,
                        b.SeriesOrder,
                        b.SeriesOrderDisplay,
                        b.DefaultCoverArtUrl,
                        // In the book's own Work order, as the book detail lists them.
                        Works = b.BookWorks
                            .OrderBy(bw => bw.Order)
                            .ThenBy(bw => bw.WorkId)
                            .Select(bw => new
                            {
                                bw.Work.Subtitle,
                                bw.Work.FirstPublishedDate,
                                Authors = bw.Work.WorkAuthors
                                    .Where(wa => wa.Role == AuthorRole.Author)
                                    .OrderBy(wa => wa.Order)
                                    .Select(wa => wa.Author.Name)
                                    .ToList(),
                                Illustrators = bw.Work.WorkAuthors
                                    .Where(wa => wa.Role == AuthorRole.Illustrator)
                                    .OrderBy(wa => wa.Order)
                                    .Select(wa => wa.Author.Name)
                                    .ToList(),
                            })
                            .ToList(),
                        Editions = b.Editions
                            .Select(e => new
                            {
                                e.Format,
                                PublisherName = e.Publisher == null ? null : e.Publisher.Name,
                            })
                            .ToList(),
                    })
                    .ToList(),
            })
            .FirstOrDefaultAsync(ct);
        if (series is null) return null;

        var books = series.Books
            .OrderBy(b => b.SeriesOrder ?? int.MaxValue)
            .ThenBy(b => b.Title)
            .Select(b => new SeriesPageBook(
                b.Id,
                b.Title,
                b.Works.Count == 1 ? b.Works[0].Subtitle : null,
                SeriesBookAuthors.Display(b.Works.Select(w => w.Authors)),
                b.SeriesOrder,
                b.SeriesOrderDisplay,
                b.DefaultCoverArtUrl,
                b.Works.Count > 0 ? b.Works[0].FirstPublishedDate?.Year : null,
                b.Editions.Select(e => e.Format).Distinct().Order().ToList(),
                b.Works.SelectMany(w => w.Illustrators).Distinct().ToList()))
            .ToList();

        var years = books.Where(b => b.Year is not null).Select(b => b.Year!.Value).ToList();

        var publishers = series.Books
            .SelectMany(b => b.Editions)
            .Select(e => e.PublisherName)
            .OfType<string>()
            .Distinct()
            .ToList();

        var topPeople = series.Books
            .SelectMany(b => b.Works.SelectMany(w => w.Authors).Distinct())
            .GroupBy(name => name)
            .Select(g => new SeriesPagePerson(g.Key, g.Count()))
            .OrderByDescending(p => p.BookCount)
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .Take(TopPeopleCount)
            .ToList();

        return new SeriesPage(
            series.Id,
            series.Name,
            series.Author,
            series.Type,
            series.ExpectedCount,
            series.Description,
            books.Count,
            MissingOrders(series.ExpectedCount, books),
            publishers.Count == 1 ? publishers[0] : null,
            years.Count > 0 ? years.Min() : null,
            years.Count > 0 ? years.Max() : null,
            topPeople,
            books);
    }

    // A book fills its numbered slot only by the shared gap rule, and only
    // within the expected count.
    private static List<int> MissingOrders(int? expectedCount, IEnumerable<SeriesPageBook> books)
    {
        if (expectedCount is not int expected) return [];
        var filled = books
            .Where(b => SeriesSlots.OccupiesNumberedSlot(b.SeriesOrder, b.SeriesOrderDisplay)
                && b.SeriesOrder <= expected)
            .Select(b => b.SeriesOrder!.Value)
            .ToHashSet();
        return Enumerable.Range(1, expected).Where(n => !filled.Contains(n)).ToList();
    }
}
