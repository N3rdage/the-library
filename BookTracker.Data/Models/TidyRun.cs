using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BookTracker.Data.Models;

// One pass of the AI tidy-up over the library for one kind of proposal: when
// it started and ended, the book limit and any dollar limit it ran under, how far it
// got and what it spent, and how it ended. Its proposals point at it through
// TidyProposal.RunId.
//
// No relation to any aggregate; bookkeeping like AiUsage and CoverMirrorState,
// so a run never bumps Book.UpdatedAt. A run is created only through Start and
// ended only through Finish, Stop and Fail, each of which works only on a
// running run. The setters are private and EF materialises through them; the
// internal constructor serves the tests' seed (InternalsVisibleTo), and
// BookTracker.Application cannot reach it.
public class TidyRun
{
    public const int StopReasonMaxLength = 500;

    /// <summary>The largest dollar limit a run may have: far below what
    /// <see cref="SpentUsd"/>'s decimal(12,6) holds, so a run that spends one
    /// call past its limit still fits the column.</summary>
    public const decimal MaxDollarLimit = 10_000m;

    // EF materialisation.
    private TidyRun() { }

    /// <summary>Stores exactly the values given, so a test seed gets exactly
    /// what it passes.</summary>
    internal TidyRun(
        TidyProposalKind kind,
        DateTime startedAt,
        decimal? dollarLimit,
        int bookLimit,
        TidyRunState state = TidyRunState.Running,
        DateTime? finishedAt = null,
        int booksExamined = 0,
        decimal spentUsd = 0m,
        string? stopReason = null)
    {
        Kind = kind;
        StartedAt = startedAt;
        DollarLimit = dollarLimit;
        BookLimit = bookLimit;
        State = state;
        FinishedAt = finishedAt;
        BooksExamined = booksExamined;
        SpentUsd = spentUsd;
        StopReason = stopReason;
    }

    public int Id { get; private set; }

    public TidyProposalKind Kind { get; private set; }

    public DateTime StartedAt { get; private set; }

    /// <summary>Null while the run is going.</summary>
    public DateTime? FinishedAt { get; private set; }

    /// <summary>The most the run may spend, in US dollars; null when the run
    /// has no dollar limit and goes on to its book limit.</summary>
    [Column(TypeName = "decimal(10,2)")]
    public decimal? DollarLimit { get; private set; }

    /// <summary>The most books the run may examine.</summary>
    public int BookLimit { get; private set; }

    public int BooksExamined { get; private set; }

    /// <summary>US dollars spent so far. Six decimal places because a single
    /// call costs fractions of a cent.</summary>
    [Column(TypeName = "decimal(12,6)")]
    public decimal SpentUsd { get; private set; }

    public TidyRunState State { get; private set; }

    /// <summary>Why the run stopped or failed; null while it runs and when it
    /// finished on its own.</summary>
    [MaxLength(StopReasonMaxLength)]
    public string? StopReason { get; private set; }

    /// <summary>A running run of <paramref name="kind"/> started at
    /// <paramref name="now"/>. A null dollar limit means none; a given one is
    /// rounded to the cent, as its column stores it. Throws when the kind is
    /// not a defined value, a given dollar limit rounds to zero or less or
    /// exceeds <see cref="MaxDollarLimit"/>, or the book limit is below
    /// one.</summary>
    public static TidyRun Start(TidyProposalKind kind, decimal? dollarLimit, int bookLimit, DateTime now)
    {
        if (!Enum.IsDefined(kind))
            throw new DomainRuleException("Unknown tidy-up kind.");
        decimal? cents = dollarLimit is { } limit ? decimal.Round(limit, 2, MidpointRounding.AwayFromZero) : null;
        if (cents <= 0m)
            throw new DomainRuleException("The dollar limit must be more than zero.");
        if (cents > MaxDollarLimit)
            throw new DomainRuleException($"The dollar limit must be at most {MaxDollarLimit:0.00}.");
        if (bookLimit < 1)
            throw new DomainRuleException("The book limit must be at least one.");

        return new TidyRun(kind, now, cents, bookLimit);
    }

    /// <summary>Counts one more book examined and records what the run has
    /// spent so far. Allowed whatever the state, because a book examined while
    /// the run was being stopped was still examined and paid for. Throws when
    /// the spend is negative.</summary>
    public void RecordExamined(decimal spentUsd)
    {
        RecordSpend(spentUsd);
        BooksExamined++;
    }

    /// <summary>Records what the run has spent so far, for a book examined
    /// again that is already counted. Allowed whatever the state. Throws when
    /// the spend is negative.</summary>
    public void RecordSpend(decimal spentUsd)
    {
        if (spentUsd < 0m)
            throw new DomainRuleException("A run's spend cannot be negative.");
        SpentUsd = spentUsd;
    }

    /// <summary>Ends the run as through its books. Throws unless it is
    /// running.</summary>
    public void Finish(DateTime now) => End(TidyRunState.Finished, null, now);

    /// <summary>Ends the run as stopped, at a limit or by hand. Throws unless it
    /// is running or when the reason is blank; a reason longer than
    /// <see cref="StopReasonMaxLength"/> is cut to fit.</summary>
    public void Stop(string reason, DateTime now) => End(TidyRunState.Stopped, Reason(reason), now);

    /// <summary>Ends the run as failed. Throws unless it is running or when the
    /// reason is blank; a reason longer than <see cref="StopReasonMaxLength"/>
    /// is cut to fit.</summary>
    public void Fail(string reason, DateTime now) => End(TidyRunState.Failed, Reason(reason), now);

    private void End(TidyRunState state, string? reason, DateTime now)
    {
        if (State != TidyRunState.Running)
            throw new DomainRuleException($"This run has already {State.ToString().ToLowerInvariant()}.");
        State = state;
        StopReason = reason;
        FinishedAt = now;
    }

    private static string Reason(string? reason)
    {
        var trimmed = reason.TrimToNull()
            ?? throw new DomainRuleException("A stopped or failed run needs a reason.");
        return trimmed.Length > StopReasonMaxLength ? trimmed[..StopReasonMaxLength].TrimEnd() : trimmed;
    }
}
