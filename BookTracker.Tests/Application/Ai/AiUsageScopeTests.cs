using BookTracker.Application.Ai;

namespace BookTracker.Tests;

// AiUsageScope: the run id is visible inside the scope and in the async work
// it awaits, and disposing puts back what was there before.
[Trait("Category", TestCategories.Unit)]
public class AiUsageScopeTests
{
    [Fact]
    public async Task BeginTidyRun_isSeenByAwaitedWork_andGoneAfterDispose()
    {
        Assert.Null(AiUsageScope.CurrentTidyRunId);

        int? seen;
        using (AiUsageScope.BeginTidyRun(7))
        {
            seen = await Task.Run(async () =>
            {
                await Task.Yield();
                return AiUsageScope.CurrentTidyRunId;
            });
        }

        Assert.Equal(7, seen);
        Assert.Null(AiUsageScope.CurrentTidyRunId);
    }

    [Fact]
    public void Dispose_restoresAnOuterScope()
    {
        using (AiUsageScope.BeginTidyRun(1))
        {
            using (AiUsageScope.BeginTidyRun(2))
            {
                Assert.Equal(2, AiUsageScope.CurrentTidyRunId);
            }
            Assert.Equal(1, AiUsageScope.CurrentTidyRunId);
        }
        Assert.Null(AiUsageScope.CurrentTidyRunId);
    }
}
