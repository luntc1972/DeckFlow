using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Modular;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Polly.Timeout;
using RestSharp;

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
        services.TryAddSingleton<ICommanderRulesetProvider, EmbeddedCommanderRulesetProvider>();

        return services.AddSingleton(provider => new AgentRunStore(
            runRoot,
            provider.GetRequiredService<IAgentRunRootProbe>(),
            provider.GetRequiredService<TimeProvider>(),
            readGameChangerList: () => ReadGameChangerList(provider)));
    }

    internal static AgentObservationSession CreateObservationSession(
        IServiceProvider services, string runId, string dataDir, Func<string, string?> getEnvironment,
        Guid? expectedRevisionId = null, IReadOnlyDictionary<string, bool>? sealedFeatureFlags = null) =>
        new(services.GetRequiredService<AgentRunStore>(), runId, dataDir, null,
            services.GetRequiredService<TimeProvider>(), getEnvironment, expectedRevisionId: expectedRevisionId,
            sealedFeatureFlags: sealedFeatureFlags, readCommanderRulesetId: () => ReadCommanderRuleset(services)?.RulesetId);

    /// <summary>Initializes a run with the supported role keys, the Commander ruleset, and any requested Game Changer catalog seal.</summary>
    public static AgentRunInitResult Initialize(
        IServiceProvider services, AgentRunInitRequest request, IAgentUserBudgetFiles budgetFiles, DateTimeOffset startedAt)
    {
        // Both seals must describe the same ruleset, even if the provider can reload it.
        var ruleset = new Lazy<CommanderRuleset?>(() => ReadCommanderRuleset(services));
        return AgentRunInitializer.Initialize(
            request, budgetFiles, startedAt, () => ruleset.Value?.RulesetId,
            () => CreateGameChangerList(ruleset.Value), AgentRoleCountSubjects.Supported);
    }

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
        return new AgentDeckValidator(commanderFacts, catalog, () => ReadGameChangerList(services));
    }

    internal static async Task<(AgentRunCardCatalog Catalog, IReadOnlyDictionary<Guid, AgentCardFacts> VerifiedCards,
        IReadOnlyDictionary<Guid, AgentInitCardWarningReason> UnconfirmedCards)> ResolveCardCatalogAsync(
        IServiceProvider services, AgentCommandRunSpec input, CancellationToken cancellationToken)
    {
        var commanderFacts = services.GetRequiredService<IAgentCommanderFacts>();
        var scryfall = commanderFacts as AgentCommanderFactsResolver;
        var commanderIds = input.Commanders.Select(slot => slot.CardId).ToArray();
        if (scryfall is not null)
        {
            try
            {
                await scryfall.LoadAsync(commanderIds, cancellationToken);
            }
            catch (Exception exception) when (IsLookupFailure(exception, cancellationToken))
            {
                // Why: The catalog lookup can still confirm the card independently.
            }
        }

        var unconfirmedCards = new Dictionary<Guid, AgentInitCardWarningReason>();
        var (catalog, verifiedCards) = await ResolveCardCatalogAsync(services, commanderFacts,
            input.CanonicalCards.ToDictionary(pair => pair.Key, pair => (string?)pair.Value.Name),
            input.CanonicalCards, requireAll: false, cancellationToken, unconfirmedCards);
        foreach (var id in input.CanonicalCards.Keys)
        {
            if (!verifiedCards.ContainsKey(id))
            {
                unconfirmedCards.TryAdd(id, AgentInitCardWarningReason.LookupFailed);
            }
        }

        if (scryfall is not null)
        {
            foreach (var id in commanderIds)
            {
                if (verifiedCards.ContainsKey(id) && scryfall.GetFacts(id) is null)
                {
                    unconfirmedCards[id] = AgentInitCardWarningReason.LookupFailed;
                }
            }
        }

        return (catalog, verifiedCards, unconfirmedCards);
    }

    private static bool IsLookupFailure(Exception exception, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested
            && exception is (HttpRequestException or IOException or TimeoutRejectedException or OperationCanceledException);

    internal static Task<(AgentRunCardCatalog Catalog, IReadOnlyDictionary<Guid, AgentCardFacts> VerifiedCards)> ResolveCardCatalogAsync(
        IServiceProvider services, IReadOnlyList<Guid> cardIds, CancellationToken cancellationToken) =>
        ResolveCardCatalogAsync(services, services.GetService<IAgentCommanderFacts>(),
            cardIds.ToDictionary(id => id, _ => (string?)null), identities: null, requireAll: true, cancellationToken);

    private static async Task<(AgentRunCardCatalog Catalog, IReadOnlyDictionary<Guid, AgentCardFacts> VerifiedCards)> ResolveCardCatalogAsync(
        IServiceProvider services, IAgentCommanderFacts? commanderFacts, IReadOnlyDictionary<Guid, string?> expectedNames,
        IReadOnlyDictionary<Guid, AgentCommandRunSpec.CardIdentity>? identities,
        bool requireAll, CancellationToken cancellationToken,
        Dictionary<Guid, AgentInitCardWarningReason>? unconfirmedCards = null)
    {
        // Why: The verified ID response carries legality and identity for the same card.
        var identityResolver = services.GetService<IAgentCardFacts>() ?? (commanderFacts as IAgentCardFacts)
            ?? services.GetRequiredService<AgentCommanderFactsResolver>();
        var verifiedCards = new Dictionary<Guid, AgentCardFacts>();
        foreach (var batch in expectedNames.Keys.Chunk(AgentCostTable.MaxScryfallCollectionIds))
        {
            IReadOnlyList<AgentCardFacts>? resolved;
            try
            {
                resolved = await identityResolver.ResolveAsync(batch, cancellationToken);
            }
            catch (Exception exception) when (unconfirmedCards is not null && IsLookupFailure(exception, cancellationToken))
            {
                // Why: Unsent batches would likely fail too. The caller marks the remaining cards.
                break;
            }

            foreach (var card in resolved ?? [])
            {
                if (expectedNames.TryGetValue(card.CardId, out var expectedName)
                    && (expectedName is null
                        ? !string.IsNullOrWhiteSpace(card.Name) && card.Name == card.Name.Trim()
                            && card.Name.Length <= 256 && !card.Name.Any(char.IsControl)
                            && !string.IsNullOrWhiteSpace(CardNormalizer.Normalize(card.Name))
                        : CardNormalizer.Normalize(expectedName) == CardNormalizer.Normalize(card.Name)))
                {
                    verifiedCards[card.CardId] = card;
                }
            }

            if (unconfirmedCards is not null && resolved is not null)
            {
                RecordUnconfirmedBatch(unconfirmedCards, verifiedCards, batch, resolved);
            }
        }

        var cards = new Dictionary<Guid, AgentRunCatalogCard>();
        if (requireAll && verifiedCards.Count != expectedNames.Count)
        {
            return (new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind, cards), verifiedCards);
        }

        var fallbackNames = verifiedCards.Values
            .Where(NeedsLegalityFallback)
            .Select(card => card.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var fallback = await ResolveExactLegalityFallbackAsync(services, fallbackNames, cancellationToken);
        foreach (var (id, expectedName) in expectedNames)
        {
            var verifiedCard = verifiedCards.GetValueOrDefault(id);
            var fallbackCard = verifiedCard is not null && NeedsLegalityFallback(verifiedCard)
                ? fallback?.GetValueOrDefault(verifiedCard.Name)
                : null;
            var facts = verifiedCard is null
                ? null
                : ModularCardLegalityRules.CreateFacts(verifiedCard.Name, verifiedCard.TypeLine,
                    new[] { verifiedCard.OracleText }.Concat((verifiedCard.Faces ?? []).Select(face => face.OracleText)).ToArray(),
                    verifiedCard.ColorIdentity ?? fallbackCard?.ColorIdentity,
                    HasCommanderStatus(verifiedCard) ? verifiedCard.Legalities : fallbackCard?.Legalities);
            if (!requireAll || facts is not null)
            {
                cards.Add(id, new AgentRunCatalogCard
                {
                    Name = verifiedCard?.Name ?? expectedName!,
                    NameVerified = verifiedCard is not null,
                    CommanderFacts = requireAll || verifiedCard is null ? null : commanderFacts?.GetFacts(id),
                    Legality = facts,
                    TypeLine = verifiedCard?.TypeLine,
                    ManaCost = verifiedCard?.ManaCost ?? verifiedCard?.Faces?.FirstOrDefault()?.ManaCost,
                    Categories = identities?.GetValueOrDefault(id)?.Categories
                });
            }
        }

        return (new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind, cards), verifiedCards);
    }

    private static void RecordUnconfirmedBatch(Dictionary<Guid, AgentInitCardWarningReason> unconfirmedCards,
        Dictionary<Guid, AgentCardFacts> verifiedCards, Guid[] batch, IReadOnlyList<AgentCardFacts> resolved)
    {
        var returnedIds = resolved.Select(card => card.CardId).ToHashSet();
        foreach (var id in batch)
        {
            if (!verifiedCards.ContainsKey(id))
            {
                unconfirmedCards[id] = returnedIds.Contains(id) ? AgentInitCardWarningReason.NameDiffers : AgentInitCardWarningReason.NotFound;
            }
        }
    }

    private static bool NeedsLegalityFallback(AgentCardFacts card) =>
        card.ColorIdentity is null || !HasCommanderStatus(card);

    private static bool HasCommanderStatus(AgentCardFacts card) =>
        card.Legalities?.ContainsKey("commander") == true;

    private static async Task<Dictionary<string, ScryfallCard>?> ResolveExactLegalityFallbackAsync(
        IServiceProvider services, IReadOnlyList<string> names, CancellationToken cancellationToken)
    {
        if (names.Count == 0 || services.GetService<IModularCardLegalityResolver>() is null
            || services.GetService<IScryfallCardResolver>() is not { } transport)
        {
            return null;
        }

        // Why: The name catalog drops source names. Use its bounded lookup and retain only exact response matches.
        var exact = new ExactLegalityFallback(transport, names.ToHashSet(StringComparer.Ordinal));
        var resolver = new ModularCardLegalityResolver(exact,
            services.GetService<ILogger<ModularCardLegalityResolver>>() ?? NullLogger<ModularCardLegalityResolver>.Instance);
        await resolver.ResolveAsync(names, cancellationToken);
        return exact.Cards;
    }

    private sealed class ExactLegalityFallback(IScryfallCardResolver inner, HashSet<string> names) : IScryfallCardResolver
    {
        internal Dictionary<string, ScryfallCard> Cards { get; } = new(StringComparer.Ordinal);

        public async Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted)
        {
            var response = await inner.ExecuteCollectionAsync(request, cancellationToken, onRequestAdmitted);
            if ((int)response.StatusCode is >= 200 and < 300 && response.Data?.Data is { } cards)
            {
                foreach (var card in cards)
                {
                    if (names.Contains(card.Name))
                    {
                        Cards.TryAdd(card.Name, card);
                    }
                }
            }

            return response;
        }

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    internal static AgentGameChangerList? ReadGameChangerList(IServiceProvider services) =>
        CreateGameChangerList(ReadCommanderRuleset(services));

    private static AgentGameChangerList? CreateGameChangerList(CommanderRuleset? ruleset) =>
        ruleset is null ? null : AgentGameChangerList.TryCreate(
            ruleset.EffectiveDate,
            ruleset.GameChangers.Select(entry => (entry.Name, entry.Aliases)),
            name => ruleset.TryGetGameChanger(name, out _));

    private static CommanderRuleset? ReadCommanderRuleset(IServiceProvider services)
    {
        try
        {
            return services.GetService<ICommanderRulesetProvider>()?.Ruleset;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
            or JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
