using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using BookTracker.Application.Books;
using BookTracker.Data.Models;

namespace BookTracker.Tools.SetImport;

/// <summary>Reads a set file and checks all of it before anything touches the database,
/// collecting every problem it can find. A problem names its volume and field, for
/// example <c>volume 12: contributors[1].role: "Artist" is not a role</c>. The rules are
/// the ones in the tool's README.</summary>
public static partial class SetFileParser
{
    private const int SubtitleMaxLength = 300;
    private const int PersonNameMaxLength = 200;
    private const int SeriesAuthorMaxLength = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
    };

    [GeneratedRegex(@"^(\d{4})(?:-(\d{2})(?:-(\d{2}))?)?$")]
    private static partial Regex PublishedPattern();

    public static SetParseResult ParseFile(string path)
    {
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new SetParseResult(null, [$"file: cannot read \"{path}\": {e.Message}"]);
        }
        return Parse(json);
    }

    public static SetParseResult Parse(string json)
    {
        RawSetFile? raw;
        try
        {
            raw = JsonSerializer.Deserialize<RawSetFile>(json, JsonOptions);
        }
        catch (JsonException e)
        {
            return new SetParseResult(null, [$"file: {e.Path ?? "$"}: {FirstLine(e.Message)}"]);
        }

        if (raw is null)
            return new SetParseResult(null, ["file: is empty (expected an object with series and volumes)"]);

        var problems = new List<string>();
        var series = ValidateSeries(raw.Series, problems);
        var volumes = ValidateVolumes(raw.Volumes, series, problems);

        return problems.Count > 0 || series is null
            ? new SetParseResult(null, problems)
            : new SetParseResult(new SetSpec(series, volumes), problems) { Warnings = Warnings(raw.Series!) };
    }

    private static List<string> Warnings(RawSeries series) =>
        series.Type == nameof(SeriesType.Collection) && series.ExpectedCount is not null
            ? [$"series: expectedCount: {series.ExpectedCount} is not used, because only a Series keeps an expected count"]
            : [];

    private static string FirstLine(string message) => message.Split('\n')[0].Trim();

    private static SeriesSpec? ValidateSeries(RawSeries? raw, List<string> problems)
    {
        if (raw is null)
        {
            problems.Add("series: is required");
            return null;
        }

        void Add(string field, string message) => problems.Add($"series: {field}: {message}");

        var name = Text(raw.Name, "name", Book.TitleMaxLength, required: true, Add);
        var author = Text(raw.Author, "author", SeriesAuthorMaxLength, required: false, Add);
        var publisher = Text(raw.Publisher, "publisher", Publisher.NameMaxLength, required: false, Add);

        var type = ReadEnum(raw.Type, "type", SeriesType.Series, Add);
        var format = ReadEnum(raw.Format, "format", BookFormat.Hardcover, Add);
        var category = ReadEnum(raw.Category, "category", BookCategory.Fiction, Add);
        var condition = ReadEnum(raw.Condition, "condition", BookCondition.Good, Add);

        int? expected = null;
        if (raw.ExpectedCount is int count)
        {
            if (count < 1) Add("expectedCount", $"{count} is not 1 or more");
            else expected = count;
        }
        else if (type == SeriesType.Series)
        {
            Add("expectedCount", "is required when type is Series");
        }

        return new SeriesSpec(name ?? "", type, type == SeriesType.Series ? expected : null,
            author, publisher, format, category, condition);
    }

    private static List<VolumeSpec> ValidateVolumes(
        List<RawVolume?>? raw, SeriesSpec? series, List<string> problems)
    {
        var result = new List<VolumeSpec>();
        if (raw is null || raw.Count == 0)
        {
            problems.Add("volumes: at least one volume is required");
            return result;
        }

        var seenNumbers = new HashSet<int>();
        var seenIsbns = new Dictionary<string, int>();

        for (var i = 0; i < raw.Count; i++)
        {
            var v = raw[i];
            if (v is null)
            {
                problems.Add($"volumes[{i}]: is null");
                continue;
            }

            var label = v.Volume is int n ? $"volume {n}" : $"volumes[{i}]";
            void Add(string field, string message) => problems.Add($"{label}: {field}: {message}");

            var number = v.Volume;
            if (number is null) Add("volume", "is required");
            else if (number < 1) Add("volume", $"{number} is not 1 or more");
            else
            {
                if (!seenNumbers.Add(number.Value))
                    Add("volume", $"{number} appears more than once");
                if (series is { Type: SeriesType.Series, ExpectedCount: int expected } && number > expected)
                    Add("volume", $"{number} is above the series' expectedCount of {expected}");
            }

            var title = Text(v.Title, "title", Book.TitleMaxLength, required: true, Add);
            var subtitle = Text(v.Subtitle, "subtitle", SubtitleMaxLength, required: false, Add);

            bool owned = false;
            if (v.Owned is bool o) owned = o;
            else Add("owned", "is required");

            BookCondition? condition = null;
            if (v.Condition is not null)
                condition = ReadEnum<BookCondition>(v.Condition, "condition", default, Add);

            var isbn = ValidateIsbn(v.Isbn, Add);
            if (isbn is not null)
            {
                if (seenIsbns.TryGetValue(IsbnForms.Key(isbn), out var first))
                    Add("isbn", $"\"{v.Isbn}\" is also the ISBN of volume {first}");
                else if (number is int num) seenIsbns[IsbnForms.Key(isbn)] = num;
            }

            var published = ValidatePublished(v.Published, Add);

            string? cover = null;
            if (v.CoverUrl is not null)
            {
                var url = v.CoverUrl.Trim();
                if (url.Length > Book.CoverUrlMaxLength)
                    Add("coverUrl", $"is longer than {Book.CoverUrlMaxLength} characters");
                else if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                    Add("coverUrl", $"\"{v.CoverUrl}\" is not an absolute https address");
                else cover = url;
            }

            var contributors = Contributors(v.Contributors, "contributors", Add);

            var works = new List<WorkSpec>();
            if (v.Works is not null)
            {
                for (var w = 0; w < v.Works.Count; w++)
                {
                    var rw = v.Works[w];
                    var prefix = $"works[{w}]";
                    if (rw is null)
                    {
                        Add(prefix, "is null");
                        continue;
                    }
                    var wTitle = Text(rw.Title, $"{prefix}.title", Book.TitleMaxLength, required: true, Add);
                    var wSubtitle = Text(rw.Subtitle, $"{prefix}.subtitle", SubtitleMaxLength, required: false, Add);
                    var own = Contributors(rw.Contributors, $"{prefix}.contributors", Add);
                    if (own.Count == 0 && contributors.Count == 0)
                        Add($"{prefix}.contributors",
                            "none given, and the volume has no contributors to inherit");
                    if (rw.FirstPublished is int year && year is < 1 or > 9999)
                        Add($"{prefix}.firstPublished", $"{rw.FirstPublished} is not a year from 1 to 9999");
                    works.Add(new WorkSpec(wTitle ?? "", wSubtitle, own.Count > 0 ? own : contributors, rw.FirstPublished));
                }
            }

            // The rule the schema cannot express: a volume needs contributors of its own
            // unless it has works and every one of them names its own.
            if (contributors.Count == 0 && (v.Works is null || v.Works.Count == 0))
                Add("contributors", "at least one is required");

            var notes = new List<string>();
            if (v.Notes is not null)
                foreach (var line in v.Notes)
                    if (line is not null) notes.Add(line);

            if (number is int final and >= 1 && title is not null)
                result.Add(new VolumeSpec(final, title, subtitle, owned, condition, isbn, published,
                    cover, contributors, works, notes));
        }

        return result;
    }

    private static List<ContributorSpec> Contributors(
        List<RawContributor?>? raw, string field, Action<string, string> add)
    {
        var result = new List<ContributorSpec>();
        if (raw is null) return result;
        for (var i = 0; i < raw.Count; i++)
        {
            var c = raw[i];
            var prefix = $"{field}[{i}]";
            if (c is null)
            {
                add(prefix, "is null");
                continue;
            }
            var name = Text(c.Name, $"{prefix}.name", PersonNameMaxLength, required: true, add);
            var role = ReadEnum(c.Role, $"{prefix}.role", AuthorRole.Author, add, "a role");
            if (name is not null) result.Add(new ContributorSpec(name, role));
        }
        return result;
    }

    private static string? ValidateIsbn(string? raw, Action<string, string> add)
    {
        if (raw is null) return null;
        var normalised = IsbnForms.Normalise(raw);
        if (!IsbnCheck.IsValid(normalised))
        {
            add("isbn", $"\"{raw}\" is not a valid ISBN-10 or ISBN-13 (length or check digit)");
            return null;
        }
        return normalised;
    }

    private static string? ValidatePublished(string? raw, Action<string, string> add)
    {
        if (raw is null) return null;
        var m = PublishedPattern().Match(raw);
        var ok = m.Success;
        if (ok)
        {
            var year = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            ok = year >= 1;
            if (ok && m.Groups[2].Success)
            {
                var month = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                ok = month is >= 1 and <= 12;
                if (ok && m.Groups[3].Success)
                {
                    var day = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                    ok = day >= 1 && day <= DateTime.DaysInMonth(year, month);
                }
            }
        }
        if (!ok)
        {
            add("published", $"\"{raw}\" is not YYYY, YYYY-MM or YYYY-MM-DD with a real date");
            return null;
        }
        return raw;
    }

    // Trimmed text; a blank counts as missing. Reports a missing required value and one over the limit.
    private static string? Text(
        string? raw, string field, int maxLength, bool required, Action<string, string> add)
    {
        var text = raw?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            if (required || raw is not null) add(field, required ? "is required and cannot be blank" : "cannot be blank");
            return null;
        }
        if (text.Length > maxLength)
        {
            add(field, $"is {text.Length} characters, over the {maxLength} limit");
            return null;
        }
        return text;
    }

    private static T ReadEnum<T>(string? raw, string field, T fallback, Action<string, string> add, string? noun = null)
        where T : struct, Enum
    {
        if (raw is null) return fallback;
        foreach (var name in System.Enum.GetNames<T>())
            if (string.Equals(name, raw, StringComparison.Ordinal))
                return System.Enum.Parse<T>(name);
        add(field, $"\"{raw}\" is not {noun ?? $"a {typeof(T).Name}"} (one of {string.Join(", ", System.Enum.GetNames<T>())})");
        return fallback;
    }
}
