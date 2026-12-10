using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.CommanderCategoryNorms;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Discovery;
using DeckFlow.Web.Services.Scryfall;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Http;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Modular;
using DeckFlow.Web.Services;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace DeckFlow.Web.Tests.Extensions;

/// <summary>Guards tool-service composition and original Web lifetimes.</summary>
[Collection("AdminEnvSerial")]
public sealed class ToolServicesRegistrationTests
{
    private static readonly (Type ServiceType, ServiceLifetime Lifetime)[] OriginalServices =
    [
        (typeof(IGameChangerCatalogService), ServiceLifetime.Singleton),
        (typeof(ICedhLandBaselineProvider), ServiceLifetime.Singleton),
        (typeof(IRoleFloorBaselineProvider), ServiceLifetime.Singleton),
        (typeof(IManabaseBaselineProvider), ServiceLifetime.Singleton),
        (typeof(ICommanderStapleProvider), ServiceLifetime.Singleton),
        (typeof(EdhrecCardLookup), ServiceLifetime.Singleton),
        (typeof(IEdhrecCardLookup), ServiceLifetime.Singleton),
        (typeof(IEdhrecCommanderThemeService), ServiceLifetime.Singleton),
        (typeof(IMoxfieldDeckImporter), ServiceLifetime.Singleton),
        (typeof(IArchidektDeckImporter), ServiceLifetime.Singleton),
        (typeof(PacketSessionCache), ServiceLifetime.Singleton),
        (typeof(CutLabResolvedCardCache), ServiceLifetime.Singleton),
        (typeof(CutLabDeltaCache), ServiceLifetime.Singleton),
        (typeof(ICategorySuggestionService), ServiceLifetime.Scoped),
        (typeof(ICommanderCategoryService), ServiceLifetime.Scoped),
        (typeof(IDeckSyncService), ServiceLifetime.Scoped),
        (typeof(ICutLabPageService), ServiceLifetime.Scoped),
        (typeof(ICutLabFloorResolver), ServiceLifetime.Scoped),
        (typeof(ICutLabPlanAffinityFactory), ServiceLifetime.Scoped),
        (typeof(ICutLabWhatifService), ServiceLifetime.Scoped),
        (typeof(ICutLabExportService), ServiceLifetime.Scoped),
        (typeof(IDeckConvertService), ServiceLifetime.Scoped),
        (typeof(IBracketClassificationService), ServiceLifetime.Scoped),
        (typeof(IDeckPrimerPacketService), ServiceLifetime.Scoped),
        (typeof(IDeckAnalysisPacketService), ServiceLifetime.Scoped),
        (typeof(IDeckComparisonService), ServiceLifetime.Scoped),
        (typeof(IManabaseAnalysisService), ServiceLifetime.Scoped),
        (typeof(IManabaseRunService), ServiceLifetime.Scoped),
        (typeof(IDeckHistoryPageService), ServiceLifetime.Scoped),
        (typeof(IDeckModulesPageService), ServiceLifetime.Scoped),
        (typeof(ICutLabAnalysisContextBuilder), ServiceLifetime.Scoped),
        (typeof(ICutLabSimulationService), ServiceLifetime.Scoped),
        (typeof(ICutLabRoleEditService), ServiceLifetime.Scoped),
        (typeof(ICutLabUiPatchBuilder), ServiceLifetime.Scoped),
        (typeof(IDeckEntryLoader), ServiceLifetime.Scoped),
        (typeof(ICommanderCategoryNormsProvider), ServiceLifetime.Scoped),
        (typeof(IMetaGapService), ServiceLifetime.Scoped),
    ];

    [Fact]
    public async Task BuildApp_ResolvesEveryToolServiceWithOriginalLifetime()
    {
        using var dataDirectory = new RealHostDataDirectory();
        await using var app = Program.BuildApp(Array.Empty<string>());
        using var firstScope = app.Services.CreateScope();
        using var secondScope = app.Services.CreateScope();

        foreach (var (serviceType, lifetime) in OriginalServices)
        {
            Assert.Single(firstScope.ServiceProvider.GetServices(serviceType));
            var first = firstScope.ServiceProvider.GetRequiredService(serviceType);
            Assert.Same(first, firstScope.ServiceProvider.GetRequiredService(serviceType));
            var second = secondScope.ServiceProvider.GetRequiredService(serviceType);
            if (lifetime == ServiceLifetime.Singleton)
            {
                Assert.Same(first, second);
            }
            else
            {
                Assert.NotSame(first, second);
            }
        }
    }

    [Fact]
    public void AddDeckFlowToolServices_ComposesWithCliPrerequisites()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowResiliencePipelines();
        services.AddDeckFlowScryfallServices();
        services.AddSingleton<IWebHostEnvironment>(new StubWebHostEnvironment(AppContext.BaseDirectory));
        services.AddSingleton<ICategoryKnowledgeReader>(new FakeCategoryKnowledgeReader());
        services.AddSingleton<ICategoryObservationWriter>(new FakeCategoryObservationWriter());
        services.AddSingleton<IFeatureFlagCache>(new FakeFeatureFlagCache());
        services.AddDeckFlowToolServices();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        Assert.Same(scope.ServiceProvider.GetRequiredService<IScryfallCardResolver>(),
            scope.ServiceProvider.GetRequiredService<ICommanderCardSearch>());
        Assert.Same(scope.ServiceProvider.GetRequiredService<IDeckEntryLoader>(),
            scope.ServiceProvider.GetRequiredService<IDeckCommanderLoader>());
        using var otherScope = provider.CreateScope();
        Assert.Same(scope.ServiceProvider.GetRequiredService<ICommanderCardSearch>(),
            otherScope.ServiceProvider.GetRequiredService<ICommanderCardSearch>());
        Assert.NotSame(scope.ServiceProvider.GetRequiredService<IDeckCommanderLoader>(),
            otherScope.ServiceProvider.GetRequiredService<IDeckCommanderLoader>());
        Type[] toolServices =
        [
            typeof(IDeckPrimerPacketService), typeof(IDeckAnalysisPacketService),
            typeof(ICutLabPageService), typeof(IManabaseAnalysisService), typeof(IManabaseRunService),
            typeof(IDeckComparisonService), typeof(IDeckSyncService),
            typeof(ICommanderCategoryService), typeof(ICategorySuggestionService), typeof(ICardDiscoveryService),
            typeof(ICommanderCardSearch), typeof(IDeckCommanderLoader)
        ];
        foreach (var serviceType in toolServices)
        {
            Assert.NotNull(scope.ServiceProvider.GetRequiredService(serviceType));
        }
    }

    [Fact]
    public void AddDeckFlowToolServices_DescriptorsMatchProgramLifetimes()
    {
        var services = new ServiceCollection().AddDeckFlowToolServices();
        foreach (var (serviceType, lifetime) in OriginalServices)
        {
            if (serviceType == typeof(IDeckHistoryPageService) || serviceType == typeof(IDeckModulesPageService))
            {
                Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == serviceType);
                continue;
            }

            var descriptor = Assert.Single(services, descriptor => descriptor.ServiceType == serviceType);
            Assert.Equal(lifetime, descriptor.Lifetime);
        }
    }

    private sealed class StubWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = contentRootPath;

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string ApplicationName { get; set; } = "DeckFlow.Web.Tests";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

        public string ContentRootPath { get; set; } = contentRootPath;

        public string EnvironmentName { get; set; } = Environments.Production;
    }

    private sealed class FakeCategoryObservationWriter : ICategoryObservationWriter
    {
        public Task<UrlImportPersistResult> PersistUrlImportDeckAsync(string url, IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
            => Task.FromResult(new UrlImportPersistResult(false));

        public Task PersistObservedCategoriesAsync(string source, string cardName, IReadOnlyList<string> categories, int quantity = 1, string board = "mainboard", int deckCountIncrement = 0, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        [Obsolete("Use the ArchidektDeckMetadata overload; this one silently discards metadata.")]
        public Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, ArchidektDeckMetadata? metadata, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task RejectUrlDeckAsync(string urlSource, string deckId, string? commanderName, ArchidektDeckMetadata? metadata, string skipReason, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
