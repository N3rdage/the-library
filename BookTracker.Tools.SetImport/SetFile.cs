using BookTracker.Data.Models;

namespace BookTracker.Tools.SetImport;

/// <summary>A set file that passed validation, with every default applied and every
/// enum name turned into its enum value.</summary>
public sealed record SetSpec(SeriesSpec Series, IReadOnlyList<VolumeSpec> Volumes);

public sealed record SeriesSpec(
    string Name,
    SeriesType Type,
    int? ExpectedCount,
    string? Author,
    string? Publisher,
    BookFormat Format,
    BookCategory Category,
    BookCondition Condition);

public sealed record VolumeSpec(
    int Volume,
    string Title,
    string? Subtitle,
    bool Owned,
    BookCondition? Condition,
    string? Isbn,
    string? Published,
    string? CoverUrl,
    IReadOnlyList<ContributorSpec> Contributors,
    IReadOnlyList<WorkSpec> Works,
    IReadOnlyList<string> Notes);

public sealed record ContributorSpec(string Name, AuthorRole Role);

public sealed record WorkSpec(
    string Title,
    string? Subtitle,
    IReadOnlyList<ContributorSpec> Contributors,
    int? FirstPublished);

/// <summary>The outcome of reading a file: the set when there is no problem, otherwise
/// every problem found, each naming its volume and field. Warnings name a value the
/// file gives that the import does not use; they do not stop it.</summary>
public sealed record SetParseResult(SetSpec? Set, IReadOnlyList<string> Problems)
{
    public bool IsValid => Set is not null && Problems.Count == 0;

    public IReadOnlyList<string> Warnings { get; init; } = [];
}

// What System.Text.Json reads: everything nullable, enum-valued fields as strings, so a
// missing field and a wrong value are reported by the validator rather than defaulted.
internal sealed class RawSetFile
{
    public RawSeries? Series { get; set; }
    public List<RawVolume?>? Volumes { get; set; }
}

internal sealed class RawSeries
{
    public string? Name { get; set; }
    public string? Type { get; set; }
    public int? ExpectedCount { get; set; }
    public string? Author { get; set; }
    public string? Publisher { get; set; }
    public string? Format { get; set; }
    public string? Category { get; set; }
    public string? Condition { get; set; }
}

internal sealed class RawVolume
{
    public int? Volume { get; set; }
    public string? Title { get; set; }
    public string? Subtitle { get; set; }
    public bool? Owned { get; set; }
    public string? Condition { get; set; }
    public string? Isbn { get; set; }
    public string? Published { get; set; }
    public string? CoverUrl { get; set; }
    public List<RawContributor?>? Contributors { get; set; }
    public List<RawWork?>? Works { get; set; }
    public List<string?>? Notes { get; set; }
}

internal sealed class RawContributor
{
    public string? Name { get; set; }
    public string? Role { get; set; }
}

internal sealed class RawWork
{
    public string? Title { get; set; }
    public string? Subtitle { get; set; }
    public List<RawContributor?>? Contributors { get; set; }
    public int? FirstPublished { get; set; }
}
