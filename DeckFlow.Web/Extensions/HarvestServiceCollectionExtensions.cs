using DeckFlow.Web.Services.Harvest;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Web.Extensions;

/// <summary>
/// DI registration extension for the Phase 7 harvest system. Mirrors
/// <see cref="FeatureFlagsServiceCollectionExtensions.AddDeckFlowFeatureFlags"/>:
/// one extension call wires the stores, the singleton-and-hosted-service schedule
/// cache, throttle store, and the recurring scheduler service.
/// </summary>
public static class HarvestServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Phase 7 harvest services and stores. Registration order no
    /// longer matters for the stats/run-store pair because
    /// <see cref="IHarvestRunStore"/> receives <see cref="IServiceProvider"/> and
    /// resolves <see cref="IHarvestStatsAggregator"/> lazily on each invalidation,
    /// which breaks the otherwise-circular constructor graph.
    /// </summary>
    /// <param name="services">DI service collection.</param>
    /// <param name="env">Web host environment used by harvest store DI ctors.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddDeckFlowHarvest(this IServiceCollection services, IWebHostEnvironment env)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(env);

        services.AddSingleton<IHarvestStatsAggregator, HarvestStatsAggregator>();
        services.AddSingleton<IHarvestRunStore>(sp => new HarvestRunStore(
            sp.GetRequiredService<IWebHostEnvironment>(),
            sp));
        services.AddSingleton<IHarvestScheduleStore, HarvestScheduleStore>();
        services.AddSingleton<IHarvestUpdateScheduleStore, HarvestUpdateScheduleStore>();
        services.AddSingleton<IHarvestThrottleStore, HarvestThrottleStore>();

        services.AddSingleton<IHarvestMaintenanceRunStore>(provider => new HarvestMaintenanceRunStore(provider.GetRequiredService<IWebHostEnvironment>(), provider.GetRequiredService<ILogger<HarvestMaintenanceRunStore>>()));
        services.AddSingleton<HarvestAdmissionLock>();
        services.AddSingleton<HarvestMaintenanceRunner>();
        services.AddSingleton<IHarvestMaintenanceRunner>(sp => sp.GetRequiredService<HarvestMaintenanceRunner>());
        services.AddHostedService(sp => sp.GetRequiredService<HarvestMaintenanceRunner>());

        services.AddSingleton<HarvestScheduleCache>();
        services.AddSingleton<IHarvestScheduleCache>(sp => sp.GetRequiredService<HarvestScheduleCache>());
        services.AddHostedService(sp => sp.GetRequiredService<HarvestScheduleCache>());

        services.AddSingleton<HarvestUpdateScheduleCache>();
        services.AddSingleton<IHarvestUpdateScheduleCache>(sp => sp.GetRequiredService<HarvestUpdateScheduleCache>());
        services.AddHostedService(sp => sp.GetRequiredService<HarvestUpdateScheduleCache>());

        services.AddHostedService<HarvestScheduleService>();
        services.AddOptions<BoardRoleSummaryScheduleOptions>()
            .Validate(options => options.RetryDelayMinutes > 0,
                "Board-role summary retry delay must be positive.")
            .ValidateOnStart();
        services.AddSingleton<IBoardRoleSummaryScheduleStore, BoardRoleSummaryScheduleStore>();
        services.AddHostedService<BoardRoleSummaryScheduleService>();

        return services;
    }
}
