using System.Text.RegularExpressions;
using BookTracker.Data;

namespace BookTracker.Application.Series;

/// <summary>Reads the volume numbers of a numbered set from the text a person
/// types: "1-22", "1 to 180", "1–5, 8, 10-12", "1 to 180 except 7, 41", "3".
/// Items are comma separated; a range uses "-", an en dash or "to"; an optional
/// "except" clause (any case) removes numbers. Throws
/// <see cref="DomainRuleException"/> with a short message the person can act on.</summary>
public static partial class VolumeRange
{
    public const int MaxVolumes = 500;

    [GeneratedRegex(@"\bexcept\b", RegexOptions.IgnoreCase)]
    private static partial Regex ExceptWord();

    [GeneratedRegex(@"^(\d+)\s*(?:-|–|to)\s*(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex RangeItem();

    [GeneratedRegex(@"^\d+$")]
    private static partial Regex SingleItem();

    /// <summary>The sorted, distinct volume numbers the text names.</summary>
    public static IReadOnlyList<int> Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new DomainRuleException("Enter the volume numbers, for example 1-22.");

        var parts = ExceptWord().Split(text);
        if (parts.Length > 2)
            throw new DomainRuleException("Use \"except\" only once, after the volumes to add.");

        var included = ParseList(parts[0]);
        var excluded = parts.Length == 2 ? ParseList(parts[1]) : [];

        var volumes = included.Except(excluded).Order().ToList();
        if (volumes.Count == 0)
            throw new DomainRuleException("That leaves no volumes to add.");
        if (volumes.Count > MaxVolumes)
            throw TooMany();
        return volumes;
    }

    private static HashSet<int> ParseList(string list)
    {
        var numbers = new HashSet<int>();
        foreach (var item in list.Split(',', StringSplitOptions.TrimEntries))
        {
            if (item.Length == 0)
                throw new DomainRuleException("Check the commas: a volume is missing between them.");

            var range = RangeItem().Match(item);
            if (SingleItem().IsMatch(item))
            {
                numbers.Add(ToVolume(item));
            }
            else if (range.Success)
            {
                var from = ToVolume(range.Groups[1].Value);
                var to = ToVolume(range.Groups[2].Value);
                if (from > to)
                    throw new DomainRuleException($"\"{item}\" runs backwards; put the lower number first.");
                // Refuse before expanding, so a typo like 1-99999999 never allocates.
                if (to - from + 1 > MaxVolumes)
                    throw TooMany();
                for (var n = from; n <= to; n++) numbers.Add(n);
            }
            else if (item.StartsWith('-'))
            {
                throw new DomainRuleException("Volume numbers start at 1.");
            }
            else
            {
                throw new DomainRuleException(
                    $"Could not read \"{item}\". Use numbers, ranges such as 1-22, and \"except\".");
            }
        }
        return numbers;
    }

    private static int ToVolume(string digits)
    {
        if (!int.TryParse(digits, out var n) || n > 100_000)
            throw new DomainRuleException("A volume number that large is not supported.");
        if (n < 1)
            throw new DomainRuleException("Volume numbers start at 1.");
        return n;
    }

    private static DomainRuleException TooMany() =>
        new($"A set can hold at most {MaxVolumes} volumes at a time.");
}
