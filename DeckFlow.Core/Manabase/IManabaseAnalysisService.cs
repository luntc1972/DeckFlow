using DeckFlow.Core.Loading;

namespace DeckFlow.Core.Manabase;

/// <summary>
/// Loads a deck, resolves its cards through Scryfall, and runs the Core mana-base analyzer,
/// returning a <see cref="ManabaseAnalysisResult"/>. All HTTP stays in the implementation (via
/// <c>IScryfallCardResolver</c>); the Core pipeline stays pure.
/// </summary>
public interface IManabaseAnalysisService
{
    /// <summary>Analyze the mana base of the deck identified by <paramref name="deckSource"/>.</summary>
    /// <param name="deckSource">A public deck URL or pasted decklist text.</param>
    /// <param name="deckName">Optional display name for the deck (used in the ChatGPT prompt).</param>
    /// <param name="options">Mode + commander-importance knobs; defaults to Casual / Standard.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<ManabaseAnalysisResult> AnalyzeAsync(
        string deckSource,
        string? deckName,
        ManabaseAnalysisOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Analyze with request-scoped stage timing diagnostics.</summary>
    Task<ManabaseAnalysisResult> AnalyzeAsync(
        string deckSource,
        string? deckName,
        ManabaseAnalysisOptions? options,
        ManabaseStageTracker stageTracker,
        CancellationToken cancellationToken = default)
        => AnalyzeAsync(deckSource, deckName, options, cancellationToken);

    /// <summary>
    /// Analyzes an already loaded deck through the same pipeline as the source-based overloads,
    /// without re-reading or re-parsing a deck source.
    /// </summary>
    /// <param name="loadedDeck">The loaded deck. It keeps its parsed entries and import metadata.</param>
    /// <param name="deckName">Optional display name for the deck (used in the ChatGPT prompt).</param>
    /// <param name="options">Mode + commander-importance knobs; defaults to Casual / Standard.</param>
    /// <param name="stageTracker">Optional stage timing tracker. A new tracker is created when null.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The analysis result, identical in shape to the source-based overloads.</returns>
    Task<ManabaseAnalysisResult> AnalyzeLoadedDeckAsync(
        DeckSourceLoadResult loadedDeck,
        string? deckName,
        ManabaseAnalysisOptions? options = null,
        ManabaseStageTracker? stageTracker = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolve the deck and detect its reduced/alternative-cost suggestions WITHOUT running the
    /// (expensive) castability simulation. Backs the "Load deck" step so the user can review and
    /// edit the detected overrides before analysis.
    /// </summary>
    /// <param name="deckSource">A public deck URL or pasted decklist text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<ManabaseLoadResult> LoadAsync(
        string deckSource,
        CancellationToken cancellationToken = default);
}
