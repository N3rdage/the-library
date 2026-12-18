using BookTracker.Application.Books;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Series;

/// <summary>Plans a set import without writing: finds the series by name (ignoring case
/// and surrounding spaces) and says, per volume, what an import would do. A volume is
/// Add (owned, nothing at that order), Fill (owned, the one book there is a placeholder
/// as <see cref="FindPlaceholderVolume"/> defines it and still has the title Add a set
/// gave it, <see cref="BookSetTarget.TitleFor"/>), AlreadyThere (one other book there,
/// a placeholder-shaped book with any other title, as an earlier import of a volume with
/// no ISBN leaves it, or an unowned volume over a placeholder; never removed), Gap (unowned, nothing
/// there) or Conflict (two or more books at that order, or the ISBN belongs to an edition
/// of a book other than the one at that slot, a deleted book included). ISBNs match
/// whatever hyphens or spaces the stored one carries, and an ISBN-10 matches its
/// ISBN-13.</summary>
public sealed record PlanSetImport(string SeriesName, IReadOnlyList<PlanSetImportVolume> Volumes)
    : IQuery<SetImportPlan>;

/// <summary>One volume of the file: its number, whether it is owned, and its ISBN
/// already normalised (digits and a trailing X), or null.</summary>
public sealed record PlanSetImportVolume(int Volume, bool Owned, string? Isbn);

public enum SetImportVolumeStatus { Add, Fill, AlreadyThere, Gap, Conflict }

public sealed record SetImportPlan(ExistingSetSeries? Series, IReadOnlyList<SetImportVolumePlan> Volumes);

public sealed record ExistingSetSeries(int Id, string Name, SeriesType Type, int? ExpectedCount);

/// <summary>What one volume plans to: the placeholder's or existing book's id where there
/// is exactly one at the slot, and the reason for a conflict.</summary>
public sealed record SetImportVolumePlan(
    int Volume, SetImportVolumeStatus Status, int? BookId, string? Reason);

public sealed class PlanSetImportHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<PlanSetImport, SetImportPlan>
{
    private sealed record SlotBook(int Id, int Order, string Title, bool IsPlaceholder);

    private sealed record IsbnOwner(string Isbn, int BookId);

    public async Task<SetImportPlan> HandleAsync(PlanSetImport query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await PlanAsync(db, query, ct);
    }

    /// <summary>The plan read through the caller's context, so the apply command plans
    /// and writes through one.</summary>
    internal static async Task<SetImportPlan> PlanAsync(
        BookTrackerDbContext db, PlanSetImport query, CancellationToken ct)
    {
        var wanted = query.SeriesName.Trim().ToLower();
        var series = await db.Series
            .AsNoTracking()
            .Where(s => s.Name.ToLower() == wanted)
            .OrderBy(s => s.Id)
            .Select(s => new ExistingSetSeries(s.Id, s.Name, s.Type, s.ExpectedCount))
            .FirstOrDefaultAsync(ct);

        var slots = new List<SlotBook>();
        if (series is not null)
        {
            var orders = query.Volumes.Select(v => v.Volume).ToList();
            slots = await db.Books
                .AsNoTracking()
                .Where(b => b.SeriesId == series.Id && b.SeriesOrder != null && orders.Contains(b.SeriesOrder.Value))
                .Select(b => new SlotBook(
                    b.Id,
                    b.SeriesOrder!.Value,
                    b.Title,
                    b.Works.Count == 1
                        && b.Editions.Any()
                        && !b.Editions.Any(e => e.Isbn != null)
                        && !b.Works.Any(w => w.Books.Count > 1)))
                .ToListAsync(ct);
        }

        var isbns = query.Volumes
            .Where(v => v.Owned && !string.IsNullOrEmpty(v.Isbn))
            .SelectMany(v => IsbnForms.Variants(v.Isbn!))
            .Distinct()
            .ToList();
        var owners = isbns.Count == 0
            ? []
            : await db.Editions
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(e => e.Isbn != null && isbns.Contains(e.Isbn.Replace("-", "").Replace(" ", "").ToUpper()))
                .Select(e => new IsbnOwner(e.Isbn!, e.BookId))
                .ToListAsync(ct);

        var slotsByOrder = slots.ToLookup(s => s.Order);
        var ownerByIsbn = owners.GroupBy(o => IsbnForms.Key(o.Isbn)).ToDictionary(g => g.Key, g => g.First());

        var plans = query.Volumes.OrderBy(v => v.Volume).Select(v =>
        {
            var here = slotsByOrder[v.Volume].ToList();
            if (here.Count >= 2)
                return new SetImportVolumePlan(v.Volume, SetImportVolumeStatus.Conflict, null,
                    $"the series holds {here.Count} books at this volume number");

            var slot = here.FirstOrDefault();
            if (v.Owned && v.Isbn is not null
                && ownerByIsbn.TryGetValue(IsbnForms.Key(v.Isbn), out var owner)
                && (slot is null || owner.BookId != slot.Id))
                return new SetImportVolumePlan(v.Volume, SetImportVolumeStatus.Conflict, null,
                    $"ISBN {v.Isbn} already belongs to another book in the library");

            if (slot is not null)
                return v.Owned && slot.IsPlaceholder && HasAddASetTitle(slot, series!.Name)
                    ? new SetImportVolumePlan(v.Volume, SetImportVolumeStatus.Fill, slot.Id, null)
                    : new SetImportVolumePlan(v.Volume, SetImportVolumeStatus.AlreadyThere, slot.Id, null);

            return new SetImportVolumePlan(
                v.Volume, v.Owned ? SetImportVolumeStatus.Add : SetImportVolumeStatus.Gap, null, null);
        }).ToList();

        return new SetImportPlan(series, plans);
    }

    // Only Add a set gives a book this title; an imported volume with no ISBN has a
    // placeholder's shape but never its title, so it is not filled (overwritten) again.
    private static bool HasAddASetTitle(SlotBook slot, string seriesName) => string.Equals(
        slot.Title.Trim(), BookSetTarget.TitleFor(seriesName, slot.Order).Trim(), StringComparison.OrdinalIgnoreCase);
}
