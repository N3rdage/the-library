using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy;

/// <summary>
/// Says that a strategy for <see cref="Kind"/> is registered, without building
/// it: /tidy lists the kinds a run can start for from these, where resolving
/// the <see cref="ITidyStrategy"/>s themselves would build each one and its
/// dependencies (the AI provider) on page load.
/// </summary>
public sealed record TidyStrategyRegistration(TidyProposalKind Kind);

public static class TidyStrategyServiceCollectionExtensions
{
    /// <summary>Registers <typeparamref name="TStrategy"/> as the Scoped
    /// <see cref="ITidyStrategy"/> for <paramref name="kind"/>, and the kind
    /// as available. The one place a strategy is registered; its
    /// <see cref="ITidyStrategy.Kind"/> must be <paramref name="kind"/>.</summary>
    public static IServiceCollection AddTidyStrategy<TStrategy>(this IServiceCollection services, TidyProposalKind kind)
        where TStrategy : class, ITidyStrategy
    {
        services.AddScoped<ITidyStrategy, TStrategy>();
        services.AddSingleton(new TidyStrategyRegistration(kind));
        return services;
    }
}
