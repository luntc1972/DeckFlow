using DeckFlow.Core.Agent;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge.Discovery;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Modular;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Polly.Registry;

namespace DeckFlow.Web.Extensions;

/// <summary>
/// DI registration extension for DeckFlow Scryfall-backed services.
/// Extracts Scryfall lookup, search, set, tagger, and commander-search wiring from Program.cs.
/// </summary>
public static class ScryfallServiceCollectionExtensions
{
    /// <summary>
    /// Registers Scryfall card lookup, card search, set, tagger-lookup, commander-search,
    /// ban-list, spellbook, EDH Top-16, and related support singletons.
    /// </summary>
    /// <remarks>
    /// Depends on: <c>AddDeckFlowHttpClients()</c> (named clients),
    /// <c>AddDeckFlowResiliencePipelines()</c> (<see cref="ResiliencePipelineProvider{TKey}"/>),
    /// and <c>AddMemoryCache()</c> being registered before this call.
    /// </remarks>
    /// <param name="services">DI service collection.</param>
    /// <param name="includeAgentDetail">Whether Spellbook lookups include inventory details and totals beyond the display caps.</param>
    /// <param name="proofTargets">Sealed package entry names, or null to use the standard lookup.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddDeckFlowScryfallServices(
        this IServiceCollection services, bool includeAgentDetail = false,
        IReadOnlyList<IReadOnlyList<string>>? proofTargets = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        // IScryfallRestClientFactory - defined in Task 4 with static back-compat shim;
        // full IHttpClientFactory wiring lands in Task 10.
        services.AddSingleton<IScryfallRestClientFactory>(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            return new ScryfallRestClientFactory(
                () => httpClientFactory.CreateClient(ScryfallRestClientFactory.HttpClientName));
        });

        services.AddSingleton<ICommanderSearchService>(sp =>
            new ScryfallCommanderSearchService(
                sp.GetRequiredService<IScryfallRestClientFactory>(),
                sp.GetRequiredService<ResiliencePipelineProvider<string>>(),
                sp.GetRequiredService<IMemoryCache>()));
        services.AddSingleton<ICardSearchService>(sp =>
            new ScryfallCardSearchService(
                sp.GetRequiredService<IScryfallRestClientFactory>(),
                sp.GetRequiredService<ResiliencePipelineProvider<string>>(),
                sp.GetRequiredService<IMemoryCache>()));
        services.AddSingleton<ICommanderCardFinder>(sp =>
            new ScryfallCommanderCardFinder(
                sp.GetRequiredService<IScryfallRestClientFactory>(),
                sp.GetRequiredService<ResiliencePipelineProvider<string>>(),
                sp.GetRequiredService<IMemoryCache>(),
                sp.GetRequiredService<ICommanderRulesetProvider>(),
                sp.GetRequiredService<IScryfallCardResolver>()));
        services.AddSingleton<ICardDiscoveryProvider>(sp =>
            new ScryfallCardDiscoveryProvider(
                sp.GetRequiredService<IScryfallRestClientFactory>(),
                sp.GetRequiredService<ResiliencePipelineProvider<string>>(),
                sp.GetRequiredService<ICommanderRulesetProvider>()));
        services.AddSingleton<CardLookupCache>();
        services.AddSingleton(sp =>
            new ScryfallCardLookupService(
                sp.GetRequiredService<IScryfallRestClientFactory>(),
                sp.GetRequiredService<ResiliencePipelineProvider<string>>(),
                sp.GetRequiredService<CardLookupCache>(),
                rulingsCache: sp.GetRequiredService<IMemoryCache>()));
        services.AddSingleton<ICardLookupService>(sp => sp.GetRequiredService<ScryfallCardLookupService>());
        services.AddSingleton<IScryfallRulingsSource>(sp => sp.GetRequiredService<ScryfallCardLookupService>());
        // Why: a partial container without the flag cache must still compose.
        services.AddSingleton(sp => new ScryfallCollectionCardCache(
            sp.GetService<IFeatureFlagCache>(),
            sp.GetService<ILogger<ScryfallCollectionCardCache>>()));
        services.AddSingleton<IScryfallCardResolver>(sp =>
            new ScryfallCardResolver(
                sp.GetRequiredService<IScryfallRestClientFactory>(),
                sp.GetRequiredService<ResiliencePipelineProvider<string>>(),
                sp.GetRequiredService<ScryfallCollectionCardCache>()));
        // Each validation run loads its own facts snapshot; never share mutable facts across runs.
        services.AddTransient<AgentCommanderFactsResolver>();
        services.AddTransient<IAgentCommanderFacts>(sp => sp.GetRequiredService<AgentCommanderFactsResolver>());
        services.AddSingleton<IScryfallCollectionProtocol>(sp => new ScryfallCollectionProtocol(
            sp.GetRequiredService<IScryfallCardResolver>()));
        services.AddSingleton(sp => new ScryfallReferenceResolver(
            sp.GetRequiredService<IScryfallCollectionProtocol>(),
            sp.GetRequiredService<ScryfallCollectionCardCache>()));
        services.AddSingleton<ICanonicalCardNameResolver, ScryfallCanonicalCardNameResolver>();
        services.AddSingleton<IMechanicLookupService, WotcMechanicLookupService>();
        services.AddSingleton<ICommanderRulesetProvider, EmbeddedCommanderRulesetProvider>();
        services.AddSingleton<ICommanderBanListService, CommanderBanListService>();
        services.AddSingleton<ICommanderSpellbookService>(sp =>
            CommanderSpellbookComposition.Create(
                sp.GetRequiredService<IHttpClientFactory>(),
                sp.GetRequiredService<ResiliencePipelineProvider<string>>(),
                sp.GetRequiredService<IMemoryCache>(),
                sp.GetRequiredService<ICanonicalCardNameResolver>(),
                sp.GetService<ILoggerFactory>()?.CreateLogger(CommanderSpellbookComposition.LoggerCategory),
                includeAgentDetail: includeAgentDetail,
                proofTargets: proofTargets));
        services.AddSingleton<ICompleteComboLookup>(sp =>
            (ICompleteComboLookup)sp.GetRequiredService<ICommanderSpellbookService>());
        services.AddSingleton<IScryfallSetService>(sp =>
            new ScryfallSetService(
                sp.GetRequiredService<IScryfallRestClientFactory>(),
                sp.GetRequiredService<ResiliencePipelineProvider<string>>(),
                sp.GetRequiredService<IMemoryCache>(),
                sp.GetRequiredService<IMechanicLookupService>()));
        services.AddSingleton<IEdhTop16Client, EdhTop16Client>();
        services.AddSingleton<IScryfallTaggerLookupService, OracleTagCardIndexLookupService>();

        return services;
    }
}
