using DeckFlow.Core.Bracket;
using DeckFlow.Core.Commander;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Diffing;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.CommanderCategoryNorms;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Discovery;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Modular;
using DeckFlow.Web.Services;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using RestSharp;
using Xunit;
using DeckFlow.Core.Analysis.Comparison;
using DeckFlow.Core.Knowledge.Discovery;
using DeckFlow.Core.Analysis.Primer;
using DeckFlow.Core.Analysis.Packets;

namespace DeckFlow.Web.Tests.Extensions;

/// <summary>Guards tool-service composition and original Web lifetimes.</summary>
[Collection("AdminEnvSerial")]
public sealed class ToolServicesRegistrationTests
{
    private static readonly (Type ServiceType, ServiceLifetime Lifetime)[] OriginalServices =
    [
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
        (typeof(ICutLabAnalysisService), ServiceLifetime.Scoped),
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
        (typeof(MemoizingDeckEntryLoader), ServiceLifetime.Scoped),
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
    public async Task WarmCommanderRuleset_RegisteredProvider_LoadsRulesetForStartupAndDeckModules()
    {
        using var dataDirectory = new RealHostDataDirectory();
        await using var app = Program.BuildApp(Array.Empty<string>());

        var ruleset = Program.WarmCommanderRuleset(app.Services);
        Assert.Equal("commander-2026-12-14", ruleset.RulesetId);
        var provider = app.Services.GetRequiredService<ICommanderRulesetProvider>();
        Assert.Same(ruleset, provider.Ruleset);

        using var scope = app.Services.CreateScope();
        Assert.Same(provider, scope.ServiceProvider.GetRequiredService<ICommanderRulesetProvider>());
        Assert.IsType<ConfigurationAnalysisService>(scope.ServiceProvider.GetRequiredService<IConfigurationAnalysisService>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddDeckFlowToolServices_ComposesWithCliPrerequisites(bool useWideOnlyFakes)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowResiliencePipelines();
        services.AddDeckFlowScryfallServices();
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(AppContext.BaseDirectory));
        services.AddSingleton<ICategoryKnowledgeReader>(new FakeCategoryKnowledgeReader());
        services.AddSingleton<ICategoryObservationWriter>(new FakeCategoryObservationWriter());
        services.AddSingleton<IFeatureFlagCache>(new FakeFeatureFlagCache());
        services.AddDeckFlowToolServices();
        if (useWideOnlyFakes)
        {
            services.AddSingleton<IScryfallCardResolver>(new FakeScryfallCardResolver());
            services.AddScoped<IDeckEntryLoader>(_ => new FakeDeckEntryLoader());
        }
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        using var otherScope = provider.CreateScope();
        // Why: resolving path-dependent bundled providers proves the generic-only host environment suffices.
        Assert.NotNull(provider.GetRequiredService<IManabaseBaselineProvider>().TryGetBracketBaseline(4));
        Assert.True(provider.GetRequiredService<ICedhLandBaselineProvider>().TryGetBaseline(["Kinnan, Bonder Prodigy"], out _, out _, out _, out _));
        Assert.Same(scope.ServiceProvider.GetRequiredService<ICommanderCardSearch>(),
            otherScope.ServiceProvider.GetRequiredService<ICommanderCardSearch>());
        Assert.NotSame(scope.ServiceProvider.GetRequiredService<IDeckCommanderLoader>(),
            otherScope.ServiceProvider.GetRequiredService<IDeckCommanderLoader>());
        Type[] toolServices =
        [
            typeof(IDeckPrimerPacketService), typeof(IDeckAnalysisPacketService),
            typeof(ICutLabAnalysisService), typeof(ICutLabPageService), typeof(IManabaseAnalysisService), typeof(IManabaseRunService),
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
    public void AddDeckFlowToolServices_ClassifierAndAnalyzerShareScopedMemoizingLoader()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowResiliencePipelines();
        services.AddDeckFlowScryfallServices();
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(AppContext.BaseDirectory));
        services.AddSingleton<ICategoryKnowledgeReader>(new FakeCategoryKnowledgeReader());
        services.AddSingleton<ICategoryObservationWriter>(new FakeCategoryObservationWriter());
        services.AddSingleton<IFeatureFlagCache>(new FakeFeatureFlagCache());
        services.AddDeckFlowToolServices();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        using var otherScope = provider.CreateScope();

        static MemoizingDeckEntryLoader Loader(object service) => Assert.IsType<MemoizingDeckEntryLoader>(
            service.GetType().GetField("_deckEntryLoader", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(service));

        // Why: the registered classifier must be the Core implementation, composed through the Web adapters.
        Assert.IsType<BracketClassificationService>(scope.ServiceProvider.GetRequiredService<IBracketClassificationService>());
        Assert.IsType<CommanderSpellbookService>(provider.GetRequiredService<ICommanderSpellbookService>());
        var first = Loader(scope.ServiceProvider.GetRequiredService<IBracketClassificationService>());
        Assert.Same(first, Loader(scope.ServiceProvider.GetRequiredService<IManabaseAnalysisService>()));
        var second = Loader(otherScope.ServiceProvider.GetRequiredService<IBracketClassificationService>());
        Assert.Same(second, Loader(otherScope.ServiceProvider.GetRequiredService<IManabaseAnalysisService>()));
        Assert.NotSame(first, second);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AddDeckFlowToolServices_AdaptersForwardArgumentsAndResults(bool nullCards)
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        IReadOnlyList<string> names = ["Commander"];
        var resolver = new FakeScryfallCardResolver { Cards = nullCards ? null : [] };
        var loader = new FakeDeckEntryLoader();
        ICommanderCardSearch search = new CommanderCardSearchAdapter(resolver);
        IDeckCommanderLoader deckLoader = new DeckCommanderLoaderAdapter(loader);

        Assert.Same(resolver.Cards, await search.SearchFallbackCardsAsync(names, token));
        Assert.Same(names, resolver.Names);
        Assert.Equal(token, resolver.Token);
        Assert.Same(loader.Result, await deckLoader.LoadFromSourceAsync(
            "deck source", UnrecognizedPasteBehavior.PropagateParseException, token));
        Assert.Equal("deck source", loader.Source);
        Assert.Equal(UnrecognizedPasteBehavior.PropagateParseException, loader.Behavior);
        Assert.Equal(token, loader.Token);
    }

    private sealed class FakeScryfallCardResolver : IScryfallCardResolver
    {
        public IReadOnlyList<ScryfallCard>? Cards { get; init; } = [];
        public IReadOnlyList<string>? Names { get; private set; }
        public CancellationToken Token { get; private set; }

        public Task<IReadOnlyList<ScryfallCard>?> SearchFallbackCardsAsync(
            IReadOnlyList<string> cardNames, CancellationToken cancellationToken)
        {
            Names = cardNames;
            Token = cancellationToken;
            return Task.FromResult(Cards);
        }

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted) => throw new NotSupportedException();

        public Task<ScryfallCard?> SearchFallbackCardAsync(
            string cardName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(
            string cardName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ScryfallCard?> ResolveSingleAsync(
            string cardName, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeDeckEntryLoader : IDeckEntryLoader
    {
        public DeckSourceLoadResult Result { get; } = new([], "import notice");
        public string? Source { get; private set; }
        public UnrecognizedPasteBehavior Behavior { get; private set; }
        public CancellationToken Token { get; private set; }

        public Task<DeckSourceLoadResult> LoadFromSourceAsync(
            string deckSource, UnrecognizedPasteBehavior unrecognizedBehavior, CancellationToken cancellationToken)
        {
            Source = deckSource;
            Behavior = unrecognizedBehavior;
            Token = cancellationToken;
            return Task.FromResult(Result);
        }

        public Task<List<DeckEntry>> LoadAsync(
            DeckLoadRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void ValidateCommanderDeckSize(
            string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100) => throw new NotSupportedException();
    }

    private sealed class StubHostEnvironment(string contentRootPath) : IHostEnvironment
    {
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
