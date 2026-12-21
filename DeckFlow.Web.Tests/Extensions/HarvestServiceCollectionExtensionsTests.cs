using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Harvest;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Tests.Extensions;

/// <summary>
/// Tests for <see cref="HarvestServiceCollectionExtensions"/> verifying that DI registration resolves
/// harvest run store, stats, and hosted services without errors.
/// </summary>
public sealed class HarvestServiceCollectionExtensionsTests
{
    [Fact]
    public void AddDeckFlowHarvest_ResolvesRunStoreStatsAndHostedServices()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"deckflow-harvest-di-{Guid.NewGuid():N}");
        var environment = new FakeWebHostEnvironment(contentRoot);

        var services = new ServiceCollection();
        services.AddSingleton<IWebHostEnvironment>(environment);
        services.AddSingleton<ICategoryKnowledgeStore, FakeCategoryKnowledgeStore>();
        services.AddCategoryKnowledgeRoleForwarding();
        services.AddSingleton<IFeatureFlagCache, FakeFeatureFlagCache>();
        services.AddSingleton<IArchidektCacheJobService, FakeArchidektCacheJobService>();
        services.AddMemoryCache();
        services.AddLogging();
        services.AddDeckFlowHarvest(environment);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });

        Assert.IsType<HarvestRunStore>(provider.GetRequiredService<IHarvestRunStore>());
        Assert.IsType<HarvestStatsAggregator>(provider.GetRequiredService<IHarvestStatsAggregator>());
        Assert.IsType<HarvestScheduleCache>(provider.GetRequiredService<IHarvestScheduleCache>());
        Assert.IsType<HarvestUpdateScheduleStore>(provider.GetRequiredService<IHarvestUpdateScheduleStore>());
        var throttleStore = provider.GetRequiredService<IHarvestThrottleStore>();
        Assert.IsType<HarvestThrottleStore>(throttleStore);
        Assert.Same(throttleStore, provider.GetRequiredService<IHarvestThrottleStore>());
        var updateCache = provider.GetRequiredService<HarvestUpdateScheduleCache>();
        Assert.Same(updateCache, provider.GetRequiredService<IHarvestUpdateScheduleCache>());

        var hostedServices = provider.GetServices<IHostedService>().ToArray();
        Assert.Contains(hostedServices, service => service is HarvestScheduleCache);
        Assert.Contains(hostedServices, service => service is HarvestScheduleService);
        Assert.Contains(hostedServices, service => service is BoardRoleSummaryScheduleService);
        Assert.Same(provider.GetRequiredService<ICategoryKnowledgeStore>(), provider.GetRequiredService<IBoardRoleSummaryMaintenance>());
        Assert.Contains(hostedServices, service => service is HarvestUpdateScheduleCache);
        Assert.True(Array.FindIndex(hostedServices, service => service is HarvestUpdateScheduleCache) < Array.FindIndex(hostedServices, service => service is HarvestScheduleService));
    }

    [Fact]
    public void AddDeckFlowHarvest_RegistersMaintenanceRunnerAsHostedSingleton()
    {
        var environment = new FakeWebHostEnvironment(Path.Combine(Path.GetTempPath(), $"deckflow-harvest-maintenance-di-{Guid.NewGuid():N}"));
        var services = new ServiceCollection();
        services.AddSingleton<IWebHostEnvironment>(environment);
        services.AddSingleton<ICategoryKnowledgeStore, FakeCategoryKnowledgeStore>();
        services.AddCategoryKnowledgeRoleForwarding();
        services.AddSingleton<IFeatureFlagCache, FakeFeatureFlagCache>();
        services.AddSingleton<IArchidektCacheJobService, FakeArchidektCacheJobService>();
        services.AddMemoryCache();
        services.AddLogging();
        services.AddDeckFlowHarvest(environment);

        using var provider = services.BuildServiceProvider();
        var runner = provider.GetRequiredService<IHarvestMaintenanceRunner>();

        Assert.IsType<HarvestMaintenanceRunner>(runner);
        Assert.Same(runner, provider.GetServices<IHostedService>().Single(service => service is HarvestMaintenanceRunner));
    }

    [Fact]
    public void AddDeckFlowHarvest_RegistersMaintenanceRunStoreAsSingleton()
    {
        var environment = new FakeWebHostEnvironment(Path.Combine(Path.GetTempPath(), $"deckflow-harvest-maintenance-di-{Guid.NewGuid():N}"));
        var services = new ServiceCollection();
        services.AddSingleton<IWebHostEnvironment>(environment);
        services.AddSingleton<ICategoryKnowledgeStore, FakeCategoryKnowledgeStore>();
        services.AddCategoryKnowledgeRoleForwarding();
        services.AddSingleton<IFeatureFlagCache, FakeFeatureFlagCache>();
        services.AddSingleton<IArchidektCacheJobService, FakeArchidektCacheJobService>();
        services.AddMemoryCache();
        services.AddLogging();
        services.AddDeckFlowHarvest(environment);

        using var provider = services.BuildServiceProvider();
        Assert.Same(provider.GetRequiredService<IHarvestMaintenanceRunStore>(), provider.GetRequiredService<IHarvestMaintenanceRunStore>());
        Assert.IsType<HarvestMaintenanceRunStore>(provider.GetRequiredService<IHarvestMaintenanceRunStore>());
        var runner = provider.GetRequiredService<IHarvestMaintenanceRunner>();

        Assert.IsType<HarvestMaintenanceRunner>(runner);
        Assert.Same(runner, provider.GetServices<IHostedService>().Single(service => service is HarvestMaintenanceRunner));
    }

    [Fact]
    public void AddDeckFlowHarvest_RealJobServiceResolvesWithThrottleStoreAndBothScheduleCaches()
    {
        var environment = new FakeWebHostEnvironment(Path.Combine(Path.GetTempPath(), $"deckflow-harvest-di-{Guid.NewGuid():N}"));
        var services = new ServiceCollection();
        services.AddSingleton<IWebHostEnvironment>(environment);
        services.AddSingleton<ICategoryKnowledgeStore, FakeCategoryKnowledgeStore>();
        services.AddCategoryKnowledgeRoleForwarding();
        services.AddSingleton<IFeatureFlagCache, FakeFeatureFlagCache>();
        services.AddMemoryCache();
        services.AddLogging();
        services.AddDeckFlowHarvest(environment);
        services.AddSingleton<ArchidektCacheJobService>();
        services.AddSingleton<IArchidektCacheJobService>(sp => sp.GetRequiredService<ArchidektCacheJobService>());

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        Assert.IsType<ArchidektCacheJobService>(provider.GetRequiredService<IArchidektCacheJobService>());
    }

    private sealed class FakeArchidektCacheJobService : IArchidektCacheJobService
    {
        public Task<ArchidektCacheJobEnqueueResult> EnqueueAsync(
            HarvestRunKind kind,
            TimeSpan duration,
            HarvestTriggerSource trigger,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The DI canary only resolves services.");

        public Task<bool> CancelActiveAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }

    private sealed class FakeWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "DeckFlow.Web.Tests";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

        public string ContentRootPath { get; set; } = contentRootPath;

        public string EnvironmentName { get; set; } = Environments.Development;

        public string WebRootPath { get; set; } = contentRootPath;

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
