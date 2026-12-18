using System.Globalization;
using BookTracker.Application.Series;
using BookTracker.Application.Works;
using BookTracker.Data.Models;

namespace BookTracker.Tools.SetImport;

/// <summary>Turns a validated set file into the apply command, with the README's
/// defaults: the series' condition where a volume gives none, the notes one per line,
/// and one Work titled like the book when the volume lists no works.</summary>
public static class ApplyMapping
{
    public static ApplySetImport ToCommand(SetSpec set) => new(
        new SetImportSeries(set.Series.Name, set.Series.Type, set.Series.ExpectedCount, set.Series.Author,
            set.Series.Publisher, set.Series.Format, set.Series.Category),
        set.Volumes.Select(v =>
        {
            var (date, precision) = Published(v.Published);
            return new SetImportVolume(
                v.Volume, v.Title, v.Owned, v.Condition ?? set.Series.Condition, v.Isbn, date, precision, v.CoverUrl,
                v.Notes.Count == 0 ? null : string.Join('\n', v.Notes),
                v.Works.Count == 0
                    ? [new SetImportWork(v.Title, v.Subtitle, Contributors(v.Contributors), null)]
                    : v.Works.Select(w => new SetImportWork(w.Title, w.Subtitle, Contributors(w.Contributors), w.FirstPublished)).ToList());
        }).ToList());

    /// <summary>A validated <c>YYYY</c>, <c>YYYY-MM</c> or <c>YYYY-MM-DD</c> as a date
    /// and the precision given.</summary>
    public static (DateOnly? Date, DatePrecision Precision) Published(string? text)
    {
        if (text is null) return (null, DatePrecision.Day);
        var parts = text.Split('-').Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        return parts.Length switch
        {
            1 => (new DateOnly(parts[0], 1, 1), DatePrecision.Year),
            2 => (new DateOnly(parts[0], parts[1], 1), DatePrecision.Month),
            _ => (new DateOnly(parts[0], parts[1], parts[2]), DatePrecision.Day),
        };
    }

    private static List<ContributorInput> Contributors(IReadOnlyList<ContributorSpec> people) =>
        people.Select(c => new ContributorInput(c.Name, c.Role)).ToList();
}
