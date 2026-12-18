using BookTracker.Application.Books;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using AuthorResolver = BookTracker.Application.Authors.AuthorResolver;
using SeriesAggregate = BookTracker.Data.Models.Series;

namespace BookTracker.Application.Series;

/// <summary>Carries out a set import in one save: plans it as <see cref="PlanSetImport"/>
/// does, through the same context, then creates the series when there is none (or raises
/// an existing Series' expected count to the file's, never lowering it), adds a Book with
/// its Works, one Edition and one Copy for each add volume, and fills each placeholder.
/// Already-there and gap volumes write nothing, so a second run of the same file writes
/// nothing. Throws <see cref="DomainRuleException"/> (nothing written) when any volume
/// plans as a conflict or an entity rule refuses a value.</summary>
public sealed record ApplySetImport(SetImportSeries Series, IReadOnlyList<SetImportVolume> Volumes)
    : ICommand<SetImportResult>;

public sealed record SetImportSeries(
    string Name,
    SeriesType Type,
    int? ExpectedCount,
    string? Author,
    string? Publisher,
    BookFormat Format,
    BookCategory Category);

/// <summary>One volume with every default applied: the ISBN already normalised, the
/// notes joined, and at least one Work (the book's own when the file lists none).</summary>
public sealed record SetImportVolume(
    int Volume,
    string Title,
    bool Owned,
    BookCondition Condition,
    string? Isbn,
    DateOnly? Published,
    DatePrecision PublishedPrecision,
    string? CoverUrl,
    string? Notes,
    IReadOnlyList<SetImportWork> Works);

public sealed record SetImportWork(
    string Title, string? Subtitle, IReadOnlyList<ContributorInput> Contributors, int? FirstPublished);

/// <summary>What was written: the series, whether it was created, the expected count
/// it was raised to, and the volume numbers added and filled.</summary>
public sealed record SetImportResult(
    int SeriesId, bool SeriesCreated, int? ExpectedCountRaisedTo, IReadOnlyList<int> Added, IReadOnlyList<int> Filled);

public sealed class ApplySetImportHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<ApplySetImport, SetImportResult>
{
    public async Task<SetImportResult> HandleAsync(ApplySetImport command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var spec = command.Series;

        var plan = await PlanSetImportHandler.PlanAsync(db, new PlanSetImport(
            spec.Name, command.Volumes.Select(v => new PlanSetImportVolume(v.Volume, v.Owned, v.Isbn, v.Title)).ToList()), ct);
        var conflicts = plan.Volumes.Where(v => v.Status == SetImportVolumeStatus.Conflict).ToList();
        if (conflicts.Count > 0)
            throw new DomainRuleException(
                $"Volume {string.Join(", ", conflicts.Select(c => c.Volume))} conflicts with the library; nothing was written.");

        var byNumber = command.Volumes.ToDictionary(v => v.Volume);
        var adds = plan.Volumes.Where(p => p.Status == SetImportVolumeStatus.Add).Select(p => byNumber[p.Volume]).ToList();
        var fills = plan.Volumes.Where(p => p.Status == SetImportVolumeStatus.Fill).ToList();

        SeriesAggregate series;
        int? raised = null;
        if (plan.Series is null)
        {
            series = SeriesAggregate.Create(spec.Name, spec.Author, spec.Type, spec.ExpectedCount, null);
            db.Series.Add(series);
        }
        else
        {
            series = await db.Series.SingleAsync(s => s.Id == plan.Series.Id, ct);
            if (spec is { Type: SeriesType.Series, ExpectedCount: int want } && series.Type == SeriesType.Series
                && (series.ExpectedCount is null || want > series.ExpectedCount))
            {
                series.UpdateDetails(series.Name, series.Author, series.Type, want, series.Description);
                raised = want;
            }
        }

        var written = adds.Concat(fills.Select(f => byNumber[f.Volume])).ToList();
        // Every person resolved once, so a name new to the library on several volumes is one Author.
        var people = (await AuthorResolver.FindOrCreateAllAsync(
                written.SelectMany(v => v.Works).SelectMany(w => w.Contributors).Select(c => c.Name), db, ct))
            .ToDictionary(a => a.Name, StringComparer.OrdinalIgnoreCase);
        var publisher = written.Count == 0 ? null : await PublisherResolver.ResolveAsync(db, spec.Publisher, ct);

        List<Author> Authors(SetImportWork w) => w.Contributors
            .Where(c => c.Role == AuthorRole.Author).Select(c => people[c.Name.Trim()]).Distinct().ToList();
        List<(Author Person, AuthorRole Role)> Others(SetImportWork w) => w.Contributors
            .Where(c => c.Role != AuthorRole.Author).Select(c => (people[c.Name.Trim()], c.Role)).ToList();
        void AddWork(Book book, SetImportWork w) => Work.Create(
            book, w.Title, w.Subtitle, Year(w.FirstPublished), DatePrecision.Year, Authors(w), Others(w));

        foreach (var v in adds)
        {
            var book = Book.Create(v.Title, spec.Category, BookStatus.Unread, 0, v.Notes, v.CoverUrl);
            book.AddEdition(v.Isbn, spec.Format, null, v.Published, v.PublishedPrecision, v.CoverUrl, publisher, v.Condition);
            foreach (var w in v.Works) AddWork(book, w);
            book.AssignToSeries(series, v.Volume, null);
            db.Books.Add(book);
        }

        var fillIds = fills.Select(f => f.BookId!.Value).ToList();
        var placeholders = await db.Books
            .Include(b => b.Editions).ThenInclude(e => e.Publisher)
            .Include(b => b.BookWorks)
            // AssignAuthorship clears the loaded rows; unloaded, the old credits would stay.
            .Include(b => b.Works).ThenInclude(w => w.WorkAuthors)
            .Where(b => fillIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, ct);
        foreach (var f in fills)
        {
            var v = byNumber[f.Volume];
            var book = placeholders[f.BookId!.Value];
            book.UpdateDetails(v.Title, book.Category, v.CoverUrl ?? book.DefaultCoverArtUrl);
            if (v.Notes is not null) book.UpdateNotes(v.Notes);

            var first = v.Works[0];
            var work = book.Works.Single();
            work.UpdateDetails(first.Title, first.Subtitle);
            if (first.FirstPublished is not null) work.SetFirstPublished(Year(first.FirstPublished), DatePrecision.Year);
            work.AssignAuthorship(Authors(first), Others(first));
            foreach (var w in v.Works.Skip(1)) AddWork(book, w);

            var edition = book.Editions.OrderBy(e => e.Id).First();
            edition.UpdateDetails(
                v.Isbn ?? edition.Isbn, spec.Format,
                v.Published ?? edition.DatePrinted, v.Published is null ? edition.DatePrintedPrecision : v.PublishedPrecision,
                v.CoverUrl ?? edition.CoverUrl, publisher ?? edition.Publisher);
        }

        await SeriesNameGuard.SaveTranslatingDuplicateAsync(db, series.Name, plan.Series?.Id, ct);
        return new SetImportResult(
            series.Id, plan.Series is null, raised,
            adds.Select(v => v.Volume).ToList(), fills.Select(f => f.Volume).ToList());
    }

    private static DateOnly? Year(int? year) => year is int y ? new DateOnly(y, 1, 1) : null;
}
