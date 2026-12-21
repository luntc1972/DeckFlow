using DeckFlow.Core.Analysis.Comparison;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Loading;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Web.Services;

/// <summary>
/// Composes the Core deck-comparison service with the Web host pieces: the bounded packet
/// session cache (sized by <see cref="PacketSizeEstimator"/>) and the Web logger category.
/// </summary>
internal static class DeckComparisonComposition
{
    /// <summary>Logger category the service used while it lived in this assembly.</summary>
    internal const string LoggerCategory = "DeckFlow.Web.Services.DeckComparisonService";

    /// <summary>Creates the service, taking the logger category from the host logger factory.</summary>
    internal static DeckComparisonService Create(
        IScryfallCardResolver scryfallCardResolver,
        ScryfallReferenceResolver scryfallReferenceResolver,
        IDeckEntryLoader deckEntryLoader,
        ICommanderSpellbookService commanderSpellbookService,
        ComparisonPromptVariantRegistry comparisonPromptRegistry,
        FollowUpPromptVariantRegistry followUpPromptRegistry,
        PacketSessionCache packetCache,
        ICommanderRulesetProvider rulesetProvider,
        ILoggerFactory? loggerFactory = null)
    {
        return Create(
            scryfallCardResolver,
            scryfallReferenceResolver,
            deckEntryLoader,
            commanderSpellbookService,
            comparisonPromptRegistry,
            followUpPromptRegistry,
            packetCache,
            rulesetProvider,
            loggerFactory?.CreateLogger(LoggerCategory));
    }

    /// <summary>Creates the service with an already-built logger (test fixtures).</summary>
    internal static DeckComparisonService Create(
        IScryfallCardResolver scryfallCardResolver,
        ScryfallReferenceResolver scryfallReferenceResolver,
        IDeckEntryLoader deckEntryLoader,
        ICommanderSpellbookService commanderSpellbookService,
        ComparisonPromptVariantRegistry comparisonPromptRegistry,
        FollowUpPromptVariantRegistry followUpPromptRegistry,
        PacketSessionCache packetCache,
        ICommanderRulesetProvider rulesetProvider,
        ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(scryfallCardResolver);
        ArgumentNullException.ThrowIfNull(scryfallReferenceResolver);
        ArgumentNullException.ThrowIfNull(deckEntryLoader);
        ArgumentNullException.ThrowIfNull(commanderSpellbookService);
        ArgumentNullException.ThrowIfNull(comparisonPromptRegistry);
        ArgumentNullException.ThrowIfNull(followUpPromptRegistry);
        ArgumentNullException.ThrowIfNull(packetCache);
        ArgumentNullException.ThrowIfNull(rulesetProvider);

        // Why: the Core service only hands back the canonical key; sizing and storage stay in Web.
        return new DeckComparisonService(
            scryfallCardResolver,
            scryfallReferenceResolver,
            deckEntryLoader,
            commanderSpellbookService,
            comparisonPromptRegistry,
            followUpPromptRegistry,
            rulesetProvider,
            (key, result) => packetCache.Set(key, result, PacketSizeEstimator.EstimateSizeBytes(result)),
            logger);
    }
}
