using BookTracker.Data;
using Microsoft.EntityFrameworkCore;
using SeriesAggregate = BookTracker.Data.Models.Series;

namespace BookTracker.Application.Series;

/// <summary>What <see cref="AddBookSet"/> would do, without writing: how many
/// books it would add, which volumes the series already holds (those are
/// skipped) and the first and last default titles (null when nothing would be
/// added). The series is an existing one by id or a new one by name. Throws
/// <see cref="DomainRuleException"/> on unreadable range text or a new name that
/// is already taken, and <see cref="NotFoundException"/> for a missing series id.</summary>
public sealed record PreviewBookSet(int? SeriesId, string? SeriesName, string Range) : IQuery<BookSetPreview>;

public sealed record BookSetPreview(
    int Count,
    IReadOnlyList<int> ExistingVolumes,
    string? FirstTitle,
    string? LastTitle);

public sealed class PreviewBookSetHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<PreviewBookSet, BookSetPreview>
{
    public async Task<BookSetPreview> HandleAsync(PreviewBookSet query, CancellationToken ct = default)
    {
        var volumes = VolumeRange.Parse(query.Range);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var target = await BookSetTarget.ResolveAsync(db, query.SeriesId, query.SeriesName, track: false, ct);
        var existing = target.SeriesId is int id
            ? await BookSetTarget.ExistingVolumesAsync(db, id, volumes, ct)
            : [];

        var toAdd = volumes.Except(existing).ToList();
        return new BookSetPreview(
            toAdd.Count,
            existing,
            toAdd.Count == 0 ? null : BookSetTarget.TitleFor(target.Name, toAdd[0]),
            toAdd.Count == 0 ? null : BookSetTarget.TitleFor(target.Name, toAdd[^1]));
    }
}

/// <summary>The series a set goes into, shared by the preview and the add so the
/// two cannot disagree: an existing series by id, else a new name that must not
/// be taken.</summary>
internal sealed record BookSetTarget(int? SeriesId, string Name, SeriesAggregate? Existing)
{
    public static async Task<BookSetTarget> ResolveAsync(
        BookTrackerDbContext db, int? seriesId, string? seriesName, bool track, CancellationToken ct)
    {
        if (seriesId is int id)
        {
            // The preview only needs the name, so it reads untracked; the add
            // needs the tracked entity to attach the new books to.
            if (!track)
            {
                var existingName = await db.Series.AsNoTracking()
                    .Where(s => s.Id == id)
                    .Select(s => s.Name)
                    .FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException($"Series {id} not found.");
                return new BookSetTarget(id, existingName, null);
            }

            var series = await db.Series.FirstOrDefaultAsync(s => s.Id == id, ct)
                ?? throw new NotFoundException($"Series {id} not found.");
            return new BookSetTarget(id, series.Name, series);
        }

        var name = seriesName?.Trim();
        if (string.IsNullOrEmpty(name))
            throw new DomainRuleException("Choose a series or enter a name for a new one.");
        // Refused like CreateSeries, so a typo cannot quietly pour a set into
        // another series; the person picks the existing one instead.
        await SeriesNameGuard.EnsureUniqueAsync(db, name, excludeId: null, ct);
        return new BookSetTarget(null, name, null);
    }

    public static Task<List<int>> ExistingVolumesAsync(
        BookTrackerDbContext db, int seriesId, IReadOnlyList<int> volumes, CancellationToken ct)
    {
        var wanted = volumes.ToList();
        return db.Books
            .AsNoTracking()
            .Where(b => b.SeriesId == seriesId && b.SeriesOrder != null && wanted.Contains(b.SeriesOrder.Value))
            .Select(b => b.SeriesOrder!.Value)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(ct);
    }

    public static string TitleFor(string seriesName, int volume) => $"{seriesName}, Volume {volume}";
}
