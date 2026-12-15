using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.Modular;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.Agent;

/// <summary>Composes the agent's storage and validation services.</summary>
internal static class AgentValidationComposition
{
    /// <summary>Registers the private run store using the raw data-dir option or MTG_DATA_DIR.</summary>
    public static IServiceCollection AddRunStore(IServiceCollection services, string? dataDirOption = null,
        Func<string, string?>? getEnvironment = null)
    {
        var runRoot = string.IsNullOrWhiteSpace(dataDirOption)
            ? (getEnvironment ?? Environment.GetEnvironmentVariable)("MTG_DATA_DIR")
            : dataDirOption;

        services.AddSingleton<IAgentRunRootProbe, DriveInfoAgentRunRootProbe>();
        services.AddSingleton(TimeProvider.System);
        if (!services.Any(service => service.ServiceType == typeof(IGameChangerCatalogDigestSource)))
        {
            services.AddMemoryCache();
            services.AddDeckFlowBundledDataProviders(AppContext.BaseDirectory);
        }

        return services.AddSingleton(provider => new AgentRunStore(
            runRoot,
            provider.GetRequiredService<IAgentRunRootProbe>(),
            provider.GetRequiredService<TimeProvider>(),
            readGameChangerCatalog: () => ReadGameChangerCatalog(provider)));
    }

    /// <summary>Initializes a run with the supported role keys and seals the Game Changer catalog when requested.</summary>
    public static AgentRunInitResult Initialize(
        IServiceProvider services, AgentRunInitRequest request, IAgentUserBudgetFiles budgetFiles, DateTimeOffset startedAt) =>
        AgentRunInitializer.Initialize(
            request, budgetFiles, startedAt, () => ReadGameChangerCatalog(services), AgentRoleCountSubjects.Supported);

    /// <summary>Loads the commander facts into a fresh resolver and creates the run's validator.</summary>
    public static async Task<AgentDeckValidator> CreateValidatorAsync(
        IServiceProvider services,
        IReadOnlyCollection<Guid> commanderCardIds,
        IReadOnlyList<string> canonicalNames,
        CancellationToken cancellationToken = default)
    {
        var commanderFacts = services.GetRequiredService<AgentCommanderFactsResolver>();
        await commanderFacts.LoadAsync(commanderCardIds, cancellationToken);
        return await CreateValidatorAsync(services, commanderFacts, canonicalNames, cancellationToken);
    }

    /// <summary>Creates a validator using the run's loaded commander facts and canonical card names.</summary>
    public static async Task<AgentDeckValidator> CreateValidatorAsync(
        IServiceProvider services,
        IAgentCommanderFacts commanderFacts,
        IReadOnlyList<string> canonicalNames,
        CancellationToken cancellationToken = default)
    {
        var resolver = services.GetService<IModularCardLegalityResolver>();
        IModularCardLegalityCatalog? catalog = resolver is null
            ? null
            : await resolver.ResolveAsync(canonicalNames, cancellationToken);
        return new AgentDeckValidator(commanderFacts, catalog, () => ReadGameChangerCatalog(services));
    }

    internal static async Task<AgentCommandCardCatalog.Snapshot> ResolveCardCatalogAsync(
        IServiceProvider services, AgentCommandRunSpec input, CancellationToken cancellationToken)
    {
        var commanderFacts = services.GetRequiredService<IAgentCommanderFacts>();
        if (commanderFacts is AgentCommanderFactsResolver scryfall)
        {
            await scryfall.LoadAsync(input.Commanders.Select(slot => slot.CardId).ToArray(), cancellationToken);
        }

        return await ResolveCardCatalogAsync(services, commanderFacts,
            input.CanonicalCards.ToDictionary(pair => pair.Key, pair => (string?)pair.Value.Name),
            requireAll: false, cancellationToken);
    }

    internal static Task<AgentCommandCardCatalog.Snapshot> ResolveCardCatalogAsync(
        IServiceProvider services, IReadOnlyList<Guid> cardIds, CancellationToken cancellationToken) =>
        ResolveCardCatalogAsync(services, services.GetService<IAgentCommanderFacts>(),
            cardIds.ToDictionary(id => id, _ => (string?)null), requireAll: true, cancellationToken);

    private static async Task<AgentCommandCardCatalog.Snapshot> ResolveCardCatalogAsync(
        IServiceProvider services, IAgentCommanderFacts? commanderFacts, IReadOnlyDictionary<Guid, string?> expectedNames,
        bool requireAll, CancellationToken cancellationToken)
    {
        // Bind the name-based legality lookup to the card identified by the requested Scryfall ID.
        var identityResolver = services.GetService<IAgentCardFacts>() ?? (commanderFacts as IAgentCardFacts)
            ?? services.GetRequiredService<AgentCommanderFactsResolver>();
        var verifiedNames = new Dictionary<Guid, string>();
        foreach (var batch in expectedNames.Keys.Chunk(AgentCostTable.MaxScryfallCollectionIds))
        {
            var resolved = await identityResolver.ResolveAsync(batch, cancellationToken);
            foreach (var card in resolved ?? [])
            {
                if (expectedNames.TryGetValue(card.CardId, out var expectedName)
                    && (expectedName is null
                        ? !string.IsNullOrWhiteSpace(card.Name) && card.Name == card.Name.Trim()
                            && card.Name.Length <= 256 && !card.Name.Any(char.IsControl)
                            && !string.IsNullOrWhiteSpace(AgentCommandCardCatalog.Normalize(card.Name))
                        : AgentCommandCardCatalog.Normalize(expectedName) == AgentCommandCardCatalog.Normalize(card.Name)))
                {
                    verifiedNames[card.CardId] = card.Name;
                }
            }
        }

        var cards = new Dictionary<Guid, AgentCommandCardCatalog.Card>();
        if (requireAll && verifiedNames.Count != expectedNames.Count)
        {
            return new AgentCommandCardCatalog.Snapshot(AgentCommandCardCatalog.BlobKind, cards);
        }

        var resolver = services.GetService<IModularCardLegalityResolver>();
        var legality = resolver is null || verifiedNames.Count == 0
            ? null
            : await resolver.ResolveAsync(verifiedNames.Values.ToArray(), cancellationToken);
        foreach (var (id, expectedName) in expectedNames)
        {
            var verifiedName = verifiedNames.GetValueOrDefault(id);
            var facts = verifiedName is null ? null : legality?.GetFacts(AgentCommandCardCatalog.Normalize(verifiedName));
            if (!requireAll || facts is not null)
            {
                cards.Add(id, new AgentCommandCardCatalog.Card
                {
                    Name = verifiedName ?? expectedName!,
                    CommanderFacts = requireAll || verifiedName is null ? null : commanderFacts?.GetFacts(id),
                    Legality = facts
                });
            }
        }

        return new AgentCommandCardCatalog.Snapshot(AgentCommandCardCatalog.BlobKind, cards);
    }

    internal static GameChangerCatalogSnapshot? ReadGameChangerCatalog(IServiceProvider services)
    {
        try
        {
            return services.GetService<IGameChangerCatalogDigestSource>()?.GetCatalogSnapshot();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
