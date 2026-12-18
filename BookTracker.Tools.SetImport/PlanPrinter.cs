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
