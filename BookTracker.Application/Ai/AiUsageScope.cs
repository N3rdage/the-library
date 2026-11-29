namespace BookTracker.Application.Ai;

/// <summary>Marks the AI calls made in the current async flow as a tidy-up
/// run's, so RecordAiUsage stamps the run id on their usage rows and the run's
/// spend is counted from its own calls. The providers dispatch RecordAiUsage
/// in the flow of the call that asked, so a strategy needs nothing more than
/// to run inside <see cref="BeginTidyRun"/>.</summary>
public static class AiUsageScope
{
    private static readonly AsyncLocal<int?> TidyRun = new();

    /// <summary>The run the current flow's AI calls belong to; null outside
    /// any run.</summary>
    public static int? CurrentTidyRunId => TidyRun.Value;

    /// <summary>Marks the current flow's AI calls as run
    /// <paramref name="runId"/>'s until the returned scope is disposed, which
    /// puts back whatever was there before.</summary>
    public static IDisposable BeginTidyRun(int runId)
    {
        var previous = TidyRun.Value;
        TidyRun.Value = runId;
        return new Restore(previous);
    }

    private sealed class Restore(int? previous) : IDisposable
    {
        public void Dispose() => TidyRun.Value = previous;
    }
}
