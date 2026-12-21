using DeckFlow.Core.Analysis.Packets;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Web.Services;

/// <summary>
/// Composes the Core deck-analysis packet service with the Web host pieces: the bounded packet
/// session cache (sized by <see cref="PacketSizeEstimator"/>) and the Web logger category.
/// </summary>
internal static class DeckAnalysisPacketComposition
{
    /// <summary>Logger category the service used while it lived in this assembly.</summary>
    internal const string LoggerCategory = "DeckFlow.Web.Services.DeckAnalysisPacketService";

    /// <summary>Creates the service with the same argument order the constructor had before the move.</summary>
    internal static DeckAnalysisPacketService Create(
        IScryfallCardResolver scryfallCardResolver,
        ScryfallReferenceResolver scryfallReferenceResolver,
        IDeckEntryLoader deckEntryLoader,
        IMechanicLookupService mechanicLookupService,
        ICommanderBanListService commanderBanListService,
        IScryfallSetService scryfallSetService,
        ICommanderSpellbookService commanderSpellbookService,
        AnalysisPromptVariantRegistry analysisPromptRegistry,
        SetUpgradePromptVariantRegistry setUpgradePromptRegistry,
        PacketSessionCache packetCache,
        ICommanderRulesetProvider rulesetProvider,
        IFeatureFlagCache? flagCache = null,
        ILogger? logger = null,
        IScryfallCollectionProtocol? collectionProtocol = null,
        TimeProvider? timeProvider = null,
        ICommanderCategoryNormsProvider? normsProvider = null)
    {
        ArgumentNullException.ThrowIfNull(scryfallCardResolver);
        ArgumentNullException.ThrowIfNull(scryfallReferenceResolver);
        ArgumentNullException.ThrowIfNull(deckEntryLoader);
        ArgumentNullException.ThrowIfNull(mechanicLookupService);
        ArgumentNullException.ThrowIfNull(commanderBanListService);
        ArgumentNullException.ThrowIfNull(scryfallSetService);
        ArgumentNullException.ThrowIfNull(commanderSpellbookService);
        ArgumentNullException.ThrowIfNull(analysisPromptRegistry);
        ArgumentNullException.ThrowIfNull(setUpgradePromptRegistry);
        ArgumentNullException.ThrowIfNull(packetCache);
        ArgumentNullException.ThrowIfNull(rulesetProvider);

        // Why: the Core service only hands back the canonical key; sizing and storage stay in Web.
        return new DeckAnalysisPacketService(
            scryfallCardResolver,
            scryfallReferenceResolver,
            deckEntryLoader,
            mechanicLookupService,
            commanderBanListService,
            scryfallSetService,
            commanderSpellbookService,
            analysisPromptRegistry,
            setUpgradePromptRegistry,
            (key, result) => packetCache.Set(key, result, PacketSizeEstimator.EstimateSizeBytes(result)),
            rulesetProvider,
            flagCache,
            logger,
            collectionProtocol,
            timeProvider,
            normsProvider);
    }
}
