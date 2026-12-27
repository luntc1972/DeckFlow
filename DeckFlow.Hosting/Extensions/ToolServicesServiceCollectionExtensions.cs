using DeckFlow.Core.Bracket;
using DeckFlow.Core.Commander;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Diffing;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.Discovery;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Discovery;
using DeckFlow.Web.Services.Edhrec;
using DeckFlow.Web.Services.Goldfish;
using DeckFlow.Web.Services.Manabase;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Polly.Registry;

namespace DeckFlow.Web.Extensions;

/// <summary>Registers shared services used by deck tools.</summary>
public static class ToolServicesServiceCollectionExtensions
{
    /// <summary>Registers tool services with their original Web lifetimes and factories.</summary>
    /// <param name="services">The service collection to configure.</param>
    /// <returns>The same service collection for chaining.</returns>
    /// <remarks>
    /// Callers supply HTTP clients, resilience pipelines, Scryfall services, a generic host
    /// environment, feature flags, and category knowledge reader and observation writer.
    /// </remarks>
    public static IServiceCollection AddDeckFlowToolServices(this IServiceCollection services) =>
        services.AddDeckFlowToolServices(usePackagedBaseDirectoryFallback: false);

    /// <summary>Registers tool services as the parameterless overload does, optionally falling back per bundled-data asset to the packaged application base directory.</summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="usePackagedBaseDirectoryFallback">Enables the fallback for bundled-data providers only; other tool paths keep the host content root.</param>
    public static IServiceCollection AddDeckFlowToolServices(this IServiceCollection services, bool usePackagedBaseDirectoryFallback)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddDeckFlowBundledDataProviders(usePackagedBaseDirectoryFallback);
        return AddToolServices(services, sp => sp.GetRequiredService<IHostEnvironment>().ContentRootPath);
    }

    /// <summary>Registers tool services using the supplied content root rather than a web host.</summary>
    public static IServiceCollection AddDeckFlowToolServices(this IServiceCollection services, string contentRootPath)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRootPath);
        services.AddDeckFlowBundledDataProviders(contentRootPath);
        return AddToolServices(services, _ => contentRootPath);
    }

    private static IServiceCollection AddToolServices(IServiceCollection services, Func<IServiceProvider, string> getContentRootPath)
    {
        services.AddDeckFlowPromptVariants();
        services.AddDeckFlowPacketServices();
        services.AddScoped<ICategorySuggestionService, CategorySuggestionService>();
        services.AddSingleton<ICommanderCardSearch, CommanderCardSearchAdapter>();
        services.AddScoped<IDeckCommanderLoader, DeckCommanderLoaderAdapter>();
        services.AddScoped<ICardDiscoveryService, CardDiscoveryService>();
        services.AddScoped<ICommanderCategoryService, CommanderCategoryService>();
        services.AddScoped<IDeckSyncService, DeckSyncService>();
        services.AddScoped<ICutLabAnalysisService>(CutLabAnalysisComposition.Create);
        services.AddScoped<ICutLabRunService>(sp => new CutLabRunService(
            sp.GetRequiredService<IDeckEntryLoader>(),
            sp.GetRequiredService<ICutLabAnalysisService>(),
            UpstreamErrorMessageBuilder.BuildScryfallMessage));
        services.AddScoped<ICutLabPageService, CutLabPageService>();
        services.AddScoped<ICutLabFloorResolver, CutLabFloorResolver>();
        services.AddDeckFlowCutLabServices();
        services.AddSingleton<IEdhrecCommanderCardListSource, EdhrecCommanderCardListSource>();
        services.AddSingleton<IEdhrecCommanderThemeService>(sp => new EdhrecCommanderThemeService(
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<ResiliencePipelineProvider<string>>(),
            sp.GetRequiredService<IMemoryCache>(),
            getContentRootPath(sp),
            TimeProvider.System,
            sp.GetService<ILogger<EdhrecCommanderThemeService>>()));
        services.AddScoped<ICutLabPlanAffinityFactory, CutLabPlanAffinityFactory>();
        services.AddScoped<ICutLabWhatifService, CutLabWhatifService>();
        services.AddScoped<ICutLabExportService, CutLabExportService>();
        services.AddScoped<IDeckConvertService>(sp =>
            new DeckConvertService(
                sp.GetRequiredService<IScryfallRestClientFactory>(),
                sp.GetRequiredService<ResiliencePipelineProvider<string>>(),
                sp.GetRequiredService<IDeckEntryLoader>()));
        services.AddDeckFlowDeckImporters();
        services.AddDeckFlowManabaseServices();
        services.AddDeckFlowManabaseRunService();
        services.AddDeckFlowBracketClassification();
        services.AddScoped<GoldfishCardLoader>();
        services.AddScoped<IGoldfishPodService, GoldfishPodService>();
        services.AddScoped<IGoldfishSwapService, GoldfishSwapService>();
        services.AddScoped<ISwapInteractionService, SwapInteractionService>();
        services.AddScoped<ISwapTestRunner, SwapTestRunner>();

        return services;
    }

    /// <summary>
    /// Registers bracket classification; requires IDeckEntryLoader, ICommanderSpellbookService,
    /// ICommanderRulesetProvider and BracketPromptVariantRegistry.
    /// </summary>
    public static IServiceCollection AddDeckFlowBracketClassification(this IServiceCollection services)
    {
        services.AddMemoizingDeckEntryLoader();
        services.AddScoped<IBracketClassificationService>(sp =>
            BracketClassificationComposition.Create(
                sp.GetRequiredService<MemoizingDeckEntryLoader>(),
                sp.GetRequiredService<ICommanderSpellbookService>(),
                sp.GetRequiredService<ICommanderRulesetProvider>(),
                sp.GetRequiredService<BracketPromptVariantRegistry>(),
                sp.GetService<ILoggerFactory>()?.CreateLogger(BracketClassificationComposition.LoggerCategory)));
        return services;
    }
}
