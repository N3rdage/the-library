using BookTracker.Application.Ai;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>Read-model for the tidy-up run history: every run, newest start
/// first (id breaks a tie), with its limits, progress, spend, tokens and how it
/// ended. The models in a run's usage that have no price in
/// <see cref="Prices"/> (matched as <see cref="AiUsageCost.IsPriced"/> matches)
/// are named on its row.</summary>
public sealed record GetTidyRuns(IReadOnlyDictionary<string, AiModelPrice> Prices) : IQuery<IReadOnlyList<TidyRunRow>>;

/// <summary>One tidy-up run. <see cref="DollarLimit"/> is null when the run
/// has none. <see cref="SpentUsd"/> is the spend the runner recorded, which
/// counts priced models only; <see cref="InputTokens"/> and
/// <see cref="OutputTokens"/> are summed from every AiUsage row stamped with
/// the run, priced or not, and <see cref="UnpricedModels"/> names the models
/// among them with no price, in model order.</summary>
public sealed record TidyRunRow(
    int Id,
    TidyProposalKind Kind,
    DateTime StartedAt,
    DateTime? FinishedAt,
    decimal? DollarLimit,
    int BookLimit,
    int BooksExamined,
    decimal SpentUsd,
    TidyRunState State,
    string? StopReason,
    long InputTokens,
    long OutputTokens,
    IReadOnlyList<string> UnpricedModels);

public sealed class GetTidyRunsHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetTidyRuns, IReadOnlyList<TidyRunRow>>
{
    public async Task<IReadOnlyList<TidyRunRow>> HandleAsync(GetTidyRuns query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var runs = db.TidyRuns.OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id);
        return await ReadRowsAsync(db, runs, query.Prices, ct);
    }

    /// <summary>The rows of the given runs, in their order: the run columns
    /// and token sums in one SQL projection, then the distinct (run, model)
    /// pairs of their usage in a second, priced here. Shared with
    /// <see cref="GetRunningTidyRunHandler"/>.</summary>
    internal static async Task<List<TidyRunRow>> ReadRowsAsync(
        BookTrackerDbContext db,
        IQueryable<TidyRun> runs,
        IReadOnlyDictionary<string, AiModelPrice> prices,
        CancellationToken ct)
    {
        var usages = db.AiUsages.AsNoTracking();
        var rows = await runs
            .AsNoTracking()
            .Select(r => new
            {
                r.Id, r.Kind, r.StartedAt, r.FinishedAt, r.DollarLimit, r.BookLimit,
                r.BooksExamined, r.SpentUsd, r.State, r.StopReason,
                InputTokens = usages.Where(u => u.TidyRunId == r.Id).Sum(u => (long)u.InputTokens),
                OutputTokens = usages.Where(u => u.TidyRunId == r.Id).Sum(u => (long)u.OutputTokens),
            })
            .ToListAsync(ct);
        if (rows.Count == 0) return [];

        var ids = rows.Select(r => (int?)r.Id).ToList();
        var models = await usages
            .Where(u => ids.Contains(u.TidyRunId))
            .Select(u => new { RunId = u.TidyRunId!.Value, u.Model })
            .Distinct()
            .ToListAsync(ct);
        var unpriced = models
            .Where(m => !AiUsageCost.IsPriced(prices, m.Model))
            .GroupBy(m => m.RunId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(m => m.Model).Order(StringComparer.Ordinal).ToList());

        return rows
            .Select(r => new TidyRunRow(
                r.Id, r.Kind, r.StartedAt, r.FinishedAt, r.DollarLimit, r.BookLimit,
                r.BooksExamined, r.SpentUsd, r.State, r.StopReason, r.InputTokens, r.OutputTokens,
                unpriced.GetValueOrDefault(r.Id, [])))
            .ToList();
    }
}
