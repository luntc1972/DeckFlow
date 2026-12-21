using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Web.Services.Manabase;

/// <summary>
/// Composes the Core <see cref="ManabaseAnalysisService"/> from the raw Web adapters: the Scryfall
/// resolver and collection protocol/cache, the feature-flag cache, the category reader and Spellbook service.
/// </summary>
internal static class ManabaseAnalysisComposition
{
    /// <summary>Logger category the analysis service has always logged under (its former Web type name).</summary>
    internal const string LoggerCategory = "DeckFlow.Web.Services.Manabase.ManabaseAnalysisService";

    /// <summary>Creates the analysis service over the Scryfall transport providers.</summary>
    /// <remarks>
    /// Wraps the providers in a <c>ManabaseScryfallCardResolver</c> and the flag cache, category reader and
    /// Spellbook service in their typed Web adapters, then hands them to the Core service.
    /// </remarks>
    /// <param name="deckEntryLoader">Loads and normalizes the deck entries for a submitted source or URL.</param>
    /// <param name="scryfallCardResolver">Scryfall transport resolver wrapped by the card-resolution adapter.</param>
    /// <param name="featureFlags">Feature-flag cache; <see langword="null"/> reads every feature as off.</param>
    /// <param name="categoryKnowledge">Category knowledge reader for plan-role evidence.</param>
    /// <param name="spellbook">Commander Spellbook service for combo evidence.</param>
    /// <param name="logger">Receives stage timing and fail-open warnings; <see langword="null"/> logs nowhere.</param>
    /// <param name="cedhLandBaseline">Optional cEDH land-target baseline provider.</param>
    /// <param name="manabaseBaseline">Optional community land-count baseline provider.</param>
    /// <param name="collectionCardCache">Optional shared Scryfall collection card cache.</param>
    /// <param name="collectionProtocol">Optional shared Scryfall collection protocol.</param>
    /// <returns>The Core analysis service wired to the Web adapters.</returns>
    public static ManabaseAnalysisService Create(
        IDeckEntryLoader deckEntryLoader,
        IScryfallCardResolver scryfallCardResolver,
        IFeatureFlagCache? featureFlags = null,
        ICategoryKnowledgeReader? categoryKnowledge = null,
        ICommanderSpellbookService? spellbook = null,
        ILogger? logger = null,
        ICedhLandBaselineProvider? cedhLandBaseline = null,
        IManabaseBaselineProvider? manabaseBaseline = null,
        ScryfallCollectionCardCache? collectionCardCache = null,
        IScryfallCollectionProtocol? collectionProtocol = null)
        => new(
            deckEntryLoader,
            new ManabaseScryfallCardResolver(scryfallCardResolver, collectionProtocol, collectionCardCache),
            new ManabaseAnalysisFeatureFlags(featureFlags),
            new ManabaseRoleEvidenceProvider(
                categoryKnowledge is null ? null : categoryKnowledge.GetCategoriesForNamesAsync,
                spellbook),
            logger,
            cedhLandBaseline,
            manabaseBaseline);
}
