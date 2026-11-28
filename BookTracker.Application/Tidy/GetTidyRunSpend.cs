using BookTracker.Application.Ai;
using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>What a tidy-up run has spent, counted from the AiUsage rows
/// stamped with its id and priced with <see cref="AiUsageCost.Compute"/> as the
/// /assistant summary prices them. A model with no price adds nothing to
/// <see cref="TidyRunSpend.SpentUsd"/> and is named in
/// <see cref="TidyRunSpend.UnpricedModels"/>, so the caller knows the sum is
/// short.</summary>
public sealed record GetTidyRunSpend(int RunId, IReadOnlyDictionary<string, AiModelPrice> Prices) : IQuery<TidyRunSpend>;

public sealed record TidyRunSpend(decimal SpentUsd, IReadOnlyList<string> UnpricedModels);

public sealed class GetTidyRunSpendHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetTidyRunSpend, TidyRunSpend>
{
    public async Task<TidyRunSpend> HandleAsync(GetTidyRunSpend query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var models = await db.AiUsages
            .AsNoTracking()
            .Where(u => u.TidyRunId == query.RunId)
            .GroupBy(u => u.Model)
            .Select(g => new
            {
                Model = g.Key,
                InputTokens = g.Sum(u => (long)u.InputTokens),
                OutputTokens = g.Sum(u => (long)u.OutputTokens),
            })
            .OrderBy(g => g.Model)
            .ToListAsync(ct);

        var spent = 0m;
        var unpriced = new List<string>();
        foreach (var model in models)
        {
            var cost = AiUsageCost.Compute(query.Prices, model.Model, model.InputTokens, model.OutputTokens);
            if (cost is null) unpriced.Add(model.Model);
            else spent += cost.Value;
        }
        return new TidyRunSpend(spent, unpriced);
    }
}
