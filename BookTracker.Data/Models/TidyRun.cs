using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BookTracker.Data.Models;

// One pass of the AI tidy-up over the library for one kind of proposal: when
// it started and ended, the dollar and book limits it ran under, how far it
// got and what it spent, and how it ended. Its proposals point at it through
// TidyProposal.RunId.
//
// No relation to any aggregate; bookkeeping like AiUsage and CoverMirrorState,
// so a run never bumps Book.UpdatedAt. The setters are private and EF
// materialises through them; the internal constructor serves the tests' seed
// (InternalsVisibleTo), and BookTracker.Application cannot reach it.
public class TidyRun
{
    public const int StopReasonMaxLength = 500;

    // EF materialisation.
    private TidyRun() { }

    /// <summary>Stores exactly the values given, so a test seed gets exactly
    /// what it passes.</summary>
    internal TidyRun(
        TidyProposalKind kind,
        DateTime startedAt,
        decimal dollarLimit,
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

    /// <summary>The most the run may spend, in US dollars.</summary>
    [Column(TypeName = "decimal(10,2)")]
    public decimal DollarLimit { get; private set; }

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
}
