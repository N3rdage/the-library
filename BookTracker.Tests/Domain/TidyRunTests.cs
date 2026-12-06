using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Tests;

// TidyRun.Start, RecordExamined, RecordSpend and the three end transitions, no EF.
[Trait("Category", TestCategories.Unit)]
public class TidyRunTests
{
    private static readonly DateTime Started = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Ended = new(2026, 11, 28, 9, 30, 0, DateTimeKind.Utc);

    private static TidyRun Running() => TidyRun.Start(TidyProposalKind.BookGenres, 2.00m, 50, Started);

    [Fact]
    public void Start_isRunning_withTheLimits_andNothingDoneYet()
    {
        var run = TidyRun.Start(TidyProposalKind.Cover, 2.50m, 50, Started);

        Assert.Equal(TidyProposalKind.Cover, run.Kind);
        Assert.Equal(TidyRunState.Running, run.State);
        Assert.Equal(Started, run.StartedAt);
        Assert.Null(run.FinishedAt);
        Assert.Equal(2.50m, run.DollarLimit);
        Assert.Equal(50, run.BookLimit);
        Assert.Equal(0, run.BooksExamined);
        Assert.Equal(0m, run.SpentUsd);
        Assert.Null(run.StopReason);
    }

    [Fact]
    public void Start_withNoDollarLimit_isARunningRunWithNone()
    {
        var run = TidyRun.Start(TidyProposalKind.Cover, null, 50, Started);

        Assert.Null(run.DollarLimit);
        Assert.Equal((TidyRunState.Running, 50), (run.State, run.BookLimit));
    }

    [Fact]
    public void Start_roundsTheDollarLimitToTheCent()
    {
        Assert.Equal(1.24m, TidyRun.Start(TidyProposalKind.Cover, 1.235m, 1, Started).DollarLimit);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0.004")]
    [InlineData("10000.01")]
    [InlineData("100000000")]
    public void Start_refusesADollarLimitOutsideItsRange(string limit)
    {
        Assert.Throws<DomainRuleException>(() =>
            TidyRun.Start(TidyProposalKind.Cover, decimal.Parse(limit, System.Globalization.CultureInfo.InvariantCulture), 50, Started));
    }

    [Fact]
    public void Start_acceptsTheLargestDollarLimit()
    {
        Assert.Equal(TidyRun.MaxDollarLimit, TidyRun.Start(TidyProposalKind.Cover, TidyRun.MaxDollarLimit, 1, Started).DollarLimit);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Start_refusesABookLimitBelowOne(int bookLimit)
    {
        Assert.Throws<DomainRuleException>(() => TidyRun.Start(TidyProposalKind.Cover, 1m, bookLimit, Started));
    }

    [Fact]
    public void Start_refusesAnUndefinedKind()
    {
        Assert.Throws<DomainRuleException>(() => TidyRun.Start((TidyProposalKind)99, 1m, 1, Started));
    }

    [Fact]
    public void RecordExamined_countsOneMoreBook_andStoresTheSpend()
    {
        var run = Running();

        run.RecordExamined(0.001m);
        run.RecordExamined(0.004215m);

        Assert.Equal(2, run.BooksExamined);
        Assert.Equal(0.004215m, run.SpentUsd);
    }

    [Fact]
    public void RecordSpend_storesTheSpend_withoutCountingABook()
    {
        var run = Running();
        run.RecordExamined(0.01m);

        run.RecordSpend(0.03m);

        Assert.Equal((1, 0.03m), (run.BooksExamined, run.SpentUsd));
    }

    [Fact]
    public void RecordExamined_andRecordSpend_refuseANegativeSpend_andChangeNothing()
    {
        var run = Running();
        run.RecordExamined(0.01m);

        Assert.Throws<DomainRuleException>(() => run.RecordExamined(-0.01m));
        Assert.Throws<DomainRuleException>(() => run.RecordSpend(-0.01m));
        Assert.Equal((1, 0.01m), (run.BooksExamined, run.SpentUsd));
    }

    [Fact]
    public void RecordExamined_worksOnARunAlreadyStopped()
    {
        var run = Running();
        run.Stop("Stopped by hand", Ended);

        run.RecordExamined(0.02m);

        Assert.Equal((1, 0.02m), (run.BooksExamined, run.SpentUsd));
        Assert.Equal(TidyRunState.Stopped, run.State);
    }

    [Fact]
    public void Finish_endsWithNoReason()
    {
        var run = Running();

        run.Finish(Ended);

        Assert.Equal(TidyRunState.Finished, run.State);
        Assert.Equal(Ended, run.FinishedAt);
        Assert.Null(run.StopReason);
    }

    [Fact]
    public void Stop_andFail_storeTheTrimmedReason()
    {
        var stopped = Running();
        var failed = Running();

        stopped.Stop("  Dollar limit reached ", Ended);
        failed.Fail("The provider timed out.", Ended);

        Assert.Equal((TidyRunState.Stopped, "Dollar limit reached", Ended), (stopped.State, stopped.StopReason, stopped.FinishedAt));
        Assert.Equal((TidyRunState.Failed, "The provider timed out.", Ended), (failed.State, failed.StopReason, failed.FinishedAt));
    }

    [Fact]
    public void Fail_cutsALongReasonToFit()
    {
        var run = Running();

        run.Fail(new string('x', TidyRun.StopReasonMaxLength + 40), Ended);

        Assert.Equal(new string('x', TidyRun.StopReasonMaxLength), run.StopReason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Stop_andFail_refuseABlankReason(string reason)
    {
        Assert.Throws<DomainRuleException>(() => Running().Stop(reason, Ended));
        Assert.Throws<DomainRuleException>(() => Running().Fail(reason, Ended));
    }

    [Fact]
    public void EndTransitions_workOnlyFromRunning()
    {
        var run = Running();
        run.Stop("Stopped by hand", Ended);

        var ex = Assert.Throws<DomainRuleException>(() => run.Finish(Ended.AddMinutes(1)));
        Assert.Equal("This run has already stopped.", ex.Message);
        Assert.Throws<DomainRuleException>(() => run.Stop("Book limit reached", Ended));
        Assert.Throws<DomainRuleException>(() => run.Fail("Boom", Ended));
        Assert.Equal("Stopped by hand", run.StopReason);
        Assert.Equal(Ended, run.FinishedAt);
    }
}
