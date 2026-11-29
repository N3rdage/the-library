using System.Diagnostics;
using System.Text;
using OpenTelemetry;

namespace BookTracker.Web.Telemetry;

/// <summary>
/// Replaces query-string parameter values on every Activity with
/// <c>Redacted</c>, keeping the parameter names so the telemetry still shows
/// the request's shape (<c>?borrower=Redacted</c>). Query strings carry a
/// third party's name (the loan calendar's <c>borrower</c>), search text, and
/// outgoing API keys (<c>key=</c> on lookup calls), none of which belong in
/// Application Insights. Parameters named in <see cref="AllowedKeys"/> keep
/// their value because it is harmless and useful for diagnosis.
/// Request Activities carry the query in <c>url.query</c>. ASP.NET Core's
/// instrumentation writes it with a leading <c>?</c> and the semantic
/// convention without one, so both forms are redacted; dependency Activities
/// carry it inside <c>url.full</c>, and the older <c>http.url</c> and
/// <c>http.target</c> conventions do the same, so only what follows the first
/// <c>?</c> is redacted there. The redaction runs in <see cref="OnEnd"/> so it
/// sees the finished Activity.
/// </summary>
public class QueryRedactionProcessor : BaseProcessor<Activity>
{
    public const string Redacted = "Redacted";

    private const string QueryTag = "url.query";

    private static readonly string[] UrlTags = ["url.full", "http.url", "http.target"];

    // since is the catalog-snapshot watermark, a timestamp.
    private static readonly HashSet<string> AllowedKeys = new(["since"], StringComparer.OrdinalIgnoreCase);

    public override void OnEnd(Activity data)
    {
        if (data.GetTagItem(QueryTag) is string query && query.Length > 0)
        {
            data.SetTag(QueryTag, RedactQuery(query, query.StartsWith('?') ? 1 : 0));
        }

        foreach (var tag in UrlTags)
        {
            if (data.GetTagItem(tag) is string value && value.Contains('?'))
            {
                data.SetTag(tag, RedactQuery(value, value.IndexOf('?') + 1));
            }
        }
    }

    // Keeps everything before start (a URL's path and its '?') and redacts the
    // parameters from there on.
    private static string RedactQuery(string value, int start)
    {
        var result = new StringBuilder(value, 0, start, value.Length);

        foreach (var parameter in value[start..].Split('&'))
        {
            if (result.Length > start)
            {
                result.Append('&');
            }

            var equals = parameter.IndexOf('=');
            if (equals < 0)
            {
                result.Append(parameter);
                continue;
            }

            var key = parameter[..equals];
            result.Append(key).Append('=');
            result.Append(AllowedKeys.Contains(key) ? parameter[(equals + 1)..] : Redacted);
        }

        return result.ToString();
    }
}
