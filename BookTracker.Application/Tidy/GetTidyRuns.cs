using System.Linq.Expressions;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>Read-model for the tidy-up run history: every run, newest start
/// first (id breaks a tie), with its limits, progress, spend and how it
/// ended.</summary>
public sealed record GetTidyRuns : IQuery<IReadOnlyList<TidyRunRow>>;

public sealed record TidyRunRow(
    int Id,
    TidyProposalKind Kind,
    DateTime StartedAt,
    DateTime? FinishedAt,
    decimal DollarLimit,
    int BookLimit,
    int BooksExamined,
    decimal SpentUsd,
    TidyRunState State,
    string? StopReason);

public sealed class GetTidyRunsHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetTidyRuns, IReadOnlyList<TidyRunRow>>
{
    /// <summary>The projection to <see cref="TidyRunRow"/>, shared with
    /// <see cref="GetRunningTidyRunHandler"/>.</summary>
    internal static readonly Expression<Func<TidyRun, TidyRunRow>> ToRow = r => new TidyRunRow(
        r.Id, r.Kind, r.StartedAt, r.FinishedAt, r.DollarLimit, r.BookLimit,
        r.BooksExamined, r.SpentUsd, r.State, r.StopReason);

    public async Task<IReadOnlyList<TidyRunRow>> HandleAsync(GetTidyRuns query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        return await db.TidyRuns
            .AsNoTracking()
            .OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id)
            .Select(ToRow)
            .ToListAsync(ct);
    }
}
