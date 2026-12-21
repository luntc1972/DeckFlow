using DeckFlow.Core.Bracket;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Web.Extensions;

/// <summary>DI registration extension for DeckFlow manabase services.</summary>
public static class ManabaseServiceCollectionExtensions
{
    /// <summary>Registers the scoped manabase analysis service.</summary>
    /// <remarks>
    /// Depends on the deck entry loader, Scryfall services, cache, and optional support services
    /// being registered before this call.
    /// </remarks>
    /// <param name="services">DI service collection.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddDeckFlowManabaseServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddMemoizingDeckEntryLoader();
        services.AddScoped<IManabaseAnalysisService>(sp =>
            ManabaseAnalysisComposition.Create(
                sp.GetRequiredService<MemoizingDeckEntryLoader>(),
                sp.GetRequiredService<IScryfallCardResolver>(),
                // Why: named arguments keep the original resolution order (protocol, then cache, then optional services).
                // Require the protocol singleton so a dropped registration fails loudly instead of disabling it.
                collectionProtocol: sp.GetRequiredService<IScryfallCollectionProtocol>(),
                // Why: require the singleton so a dropped registration fails loudly instead of disabling the cache.
                collectionCardCache: sp.GetRequiredService<ScryfallCollectionCardCache>(),
                featureFlags: sp.GetService<IFeatureFlagCache>(),
                categoryKnowledge: sp.GetService<ICategoryKnowledgeReader>(),
                spellbook: sp.GetService<ICommanderSpellbookService>(),
                // Why: the factory's category string keeps the logger category the Web-hosted service used.
                logger: sp.GetService<ILoggerFactory>()?.CreateLogger(ManabaseAnalysisComposition.LoggerCategory),
                cedhLandBaseline: sp.GetService<ICedhLandBaselineProvider>(),
                manabaseBaseline: sp.GetService<IManabaseBaselineProvider>()));

        return services;
    }

    /// <summary>Registers the scoped Core mana-base run service over the existing Web providers.</summary>
    /// <remarks>
    /// Requires the manabase analysis service, feature-flag cache, bracket classification and logging to be
    /// registered. Each is resolved when the scope first asks for the runner, so a later replacement of the
    /// feature-flag cache (the CLI overlay) still applies.
    /// </remarks>
    /// <param name="services">DI service collection.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddDeckFlowManabaseRunService(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IManabaseRunService>(sp =>
            ManabaseRunComposition.Create(
                sp.GetRequiredService<IManabaseAnalysisService>(),
                sp.GetRequiredService<IFeatureFlagCache>(),
                sp.GetRequiredService<IBracketClassificationService>(),
                // Why: the factory's category string keeps the logger category the Web-hosted runner used.
                sp.GetRequiredService<ILoggerFactory>().CreateLogger(ManabaseRunComposition.LoggerCategory)));

        return services;
    }
}
