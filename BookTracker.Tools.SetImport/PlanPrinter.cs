using System.Globalization;
using BookTracker.Application.Series;
using BookTracker.Data.Models;

namespace BookTracker.Tools.SetImport;

/// <summary>Writes a set import's plan: one line per volume, the totals, the series line
/// and the cover note.</summary>
public static class PlanPrinter
{
    public static string Label(SetImportVolumeStatus status) => status switch
    {
        SetImportVolumeStatus.Add => "add",
        SetImportVolumeStatus.Fill => "fill",
        SetImportVolumeStatus.AlreadyThere => "already there",
        SetImportVolumeStatus.Gap => "gap",
        SetImportVolumeStatus.Conflict => "conflict",
        _ => status.ToString(),
    };

    /// <summary>Prints the plan; returns true when it holds a conflict.</summary>
    public static bool Print(SetSpec set, SetImportPlan plan, TextWriter output)
    {
        var titles = set.Volumes.ToDictionary(v => v.Volume, v => v.Title);

        foreach (var v in plan.Volumes.OrderBy(v => v.Volume))
        {
            var line = $"  {v.Volume,3}  {Label(v.Status),-14}{titles.GetValueOrDefault(v.Volume)}";
            if (v.Reason is not null) line += $" ({v.Reason})";
            output.WriteLine(line);
        }

        output.WriteLine();
        foreach (var status in Enum.GetValues<SetImportVolumeStatus>())
            output.WriteLine($"  {Label(status),-14}{plan.Volumes.Count(v => v.Status == status)}");

        output.WriteLine();
        output.WriteLine(SeriesLine(set.Series, plan.Series));
        output.WriteLine("Cover addresses are only checked for https here; the cover mirror fetches them after they are saved.");

        return plan.Volumes.Any(v => v.Status == SetImportVolumeStatus.Conflict);
    }

    /// <summary>The cover report: the addresses the mirror has not taken, one line each, or
    /// nothing when there are none. <paramref name="volumeByBook"/> maps a book id to its
    /// volume number; <paramref name="replacedByFile"/> holds the books whose cover the run
    /// replaces with the file's; <paramref name="nowUtc"/> tells a retry that is due from one
    /// still backing off.</summary>
    public static void PrintCoverRefusals(
        IReadOnlyList<CoverRefusal> rows, IReadOnlyDictionary<int, int> volumeByBook,
        IReadOnlySet<int> replacedByFile, DateTime nowUtc, TextWriter output)
    {
        if (rows.Count == 0) return;
        output.WriteLine();
        output.WriteLine("Cover addresses the mirror has not taken (they stay on the book; fix or clear them in the app):");
        foreach (var r in rows)
        {
            var volume = volumeByBook.TryGetValue(r.BookId, out var n) ? $"{n,3}" : "  ?";
            var which = r.Target == CoverMirrorTarget.Book ? "book cover" : "edition cover";
            var reason = replacedByFile.Contains(r.BookId)
                ? "replaced by the file's cover"
                : r.Outcome == CoverMirrorOutcome.PermanentRefusal
                    ? "refused"
                    : r.NextAttemptUtc <= nowUtc
                        ? $"failing, due for retry after {r.Attempts} attempt(s)"
                        : $"failing, next try {r.NextAttemptUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}Z after {r.Attempts} attempt(s)";
            output.WriteLine($"  {volume}  {which}  {r.Url}  {reason}");
        }
    }

    /// <summary>The books the plan fills whose volume in the file carries a cover address:
    /// <c>--apply</c> replaces their cover.</summary>
    public static IReadOnlySet<int> BooksReplacedByFile(SetSpec set, SetImportPlan plan)
    {
        var withCover = set.Volumes
            .Where(v => !string.IsNullOrWhiteSpace(v.CoverUrl))
            .Select(v => v.Volume)
            .ToHashSet();
        return plan.Volumes
            .Where(v => v.Status == SetImportVolumeStatus.Fill && v.BookId is not null && withCover.Contains(v.Volume))
            .Select(v => v.BookId!.Value)
            .ToHashSet();
    }

    public static string SeriesLine(SeriesSpec spec, ExistingSetSeries? existing)
    {
        if (existing is null)
        {
            var detail = spec.Type == SeriesType.Series
                ? $"Series, expected count {spec.ExpectedCount}"
                : "Collection";
            return $"Will create series \"{spec.Name}\" ({detail}).";
        }

        var line = $"Uses existing series \"{existing.Name}\" ({existing.Type}"
            + (existing.ExpectedCount is int have ? $", expected count {have}" : "") + ")";
        if (spec.Type == SeriesType.Series && spec.ExpectedCount is int want
            && existing.Type == SeriesType.Series && (existing.ExpectedCount is null || want > existing.ExpectedCount))
            line += existing.ExpectedCount is int from
                ? $", raising expected count from {from} to {want}"
                : $", setting expected count to {want}";
        else if (spec.Type == SeriesType.Series && existing.Type == SeriesType.Collection)
            line += ", which is a Collection, so the file's expected count is not used";
        return line + ".";
    }
}
