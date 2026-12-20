using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.CutLab;

/// <summary>Shared builder for Cut Lab's resolved-card, classification, and role-assignment analysis context.</summary>
public interface ICutLabAnalysisContextBuilder
{
    /// <summary>Builds the structural-analysis context for the current working list.</summary>
    /// <param name="workingList">Current working-list cards.</param>
    /// <param name="playExperience">Cut Lab play-experience label used to resolve the shared role mode.</param>
    /// <param name="commanderNames">Resolved commander names for the current session.</param>
    /// <param name="preResolvedCards">Optional pre-resolved cards already loaded for this intake.</param>
    /// <param name="poolKey">Optional precomputed pool key for the working list.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The analyzed cards, role assignments, and classification inputs for this working list.</returns>
    Task<CutLabAnalysisContext> BuildAsync(
        IReadOnlyList<CutLabPoolCard> workingList,
        string playExperience,
        IReadOnlyList<string> commanderNames,
        IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
        string? poolKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>Attempts to retrieve cached resolved cards for the provided pool.</summary>
    bool TryGetCachedResolvedCards(IReadOnlyList<CutLabPoolCard> workingList, out IReadOnlyList<ScryfallCardData>? cards);

    /// <summary>Resolves the current pool into Scryfall cards and their request-name mappings.</summary>
    Task<CutLabPoolResolution> ResolvePoolCardsAsync(
        IReadOnlyList<CutLabPoolCard> workingList,
        IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
        string? poolKey = null,
        bool failOpenOnLookupErrors = true,
        CancellationToken cancellationToken = default);

    /// <summary>Returns whether this builder left any names unattempted after a transient lookup failure.</summary>
    bool HasUnattemptedCards(IReadOnlyList<CutLabPoolCard> workingList) => false;

    /// <summary>Seeds the resolved-card cache for the provided working pool.</summary>
    void PrimeResolvedCardsCache(
        IReadOnlyList<CutLabPoolCard> workingList,
        IReadOnlyList<ScryfallCardData> resolvedCards,
        IReadOnlyCollection<string>? unresolvedCardNames = null);

    /// <summary>Seeds a derived pool while preserving transient lookup provenance from its source pool.</summary>
    void PrimeResolvedCardsCache(
        IReadOnlyList<CutLabPoolCard> workingList,
        IReadOnlyList<ScryfallCardData> resolvedCards,
        IReadOnlyCollection<string>? unresolvedCardNames,
        IReadOnlyList<CutLabPoolCard> unattemptedSourceWorkingList)
        => PrimeResolvedCardsCache(workingList, resolvedCards, unresolvedCardNames);

    /// <summary>Seeds the provided pool from a previously resolved superset payload when possible.</summary>
    bool TrySeedDerivedPool(
        IReadOnlyList<CutLabPoolCard> workingList,
        IReadOnlyList<ScryfallCardData> sourceCards,
        out IReadOnlyList<ScryfallCardData>? seededCards);
}
