namespace BookTracker.Mobile.Cache.Presentation;

// Short multi-line description of a failed sync for the status sheet, so a
// failure that happened out of sight can still be read afterwards.
public static class SyncErrorFormatter
{
    /// <summary>Type and message, the innermost exception's type and message
    /// when there is an inner one, and the first stack frame.</summary>
    public static string Describe(Exception ex)
    {
        var lines = new List<string> { $"{ex.GetType().Name}: {ex.Message}" };

        var innermost = ex;
        while (innermost.InnerException is { } inner) innermost = inner;
        if (!ReferenceEquals(innermost, ex))
            lines.Add($"Inner: {innermost.GetType().Name}: {innermost.Message}");

        var topFrame = ex.StackTrace?
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.Trim() ?? "(no stack)";
        lines.Add($"→ {topFrame}");

        return string.Join('\n', lines);
    }
}
