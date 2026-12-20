using DeckFlow.Core.Commander;
using DeckFlow.Core.Loading;

namespace DeckFlow.Web.Services.Bracket;

/// <summary>
/// Orchestrates the end-to-end bracket classification pipeline: load a deck, detect
/// two-card combos, evaluate the deck with the Core <see cref="DeckFlow.Core.Commander.CommanderEvaluator"/>, and build the paste
/// artifact via <see cref="DeckFlow.Web.Services.PromptBuilders.Bracket.BracketPromptVariantRegistry"/>.
/// </summary>
public interface IBracketClassificationService
{
    /// <summary>
    /// Classifies the deck identified by <paramref name="deckSource"/> into its official
    /// Commander bracket (1–5) and optionally builds a balancer prompt targeting
    /// <paramref name="targetBracketNumber"/>.
    /// </summary>
    /// <param name="deckSource">A public deck URL or pasted decklist text.</param>
    /// <param name="targetBracketNumber">Target bracket (1–5), or null for classify-only.</param>
    /// <param name="platform">The AI platform key to render the artifact for (e.g. "ChatGPT").</param>
    /// <param name="deckName">Optional display name for the deck used in the artifact header.</param>
    /// <param name="declaredExtraTurnPlan">Whether the deck has a declared multi-extra-turn plan.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The full bracket result including classification, tier list, artifact, and any import notice.</returns>
    Task<BracketClassificationResult> ClassifyAsync(
        string deckSource,
        int? targetBracketNumber,
        string platform,
        string? deckName,
        bool declaredExtraTurnPlan,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Classifies a deck the caller has already loaded, skipping source validation and loading. The exact
    /// entries, detected companion, and fallback notice are used as given.
    /// </summary>
    /// <param name="loadedDeck">The loaded deck payload; its entries must be non-null.</param>
    /// <param name="targetBracketNumber">Target bracket (1–5), or null for classify-only.</param>
    /// <param name="platform">The AI platform key to render the artifact for (e.g. "ChatGPT").</param>
    /// <param name="deckName">Optional display name for the deck used in the artifact header.</param>
    /// <param name="declaredExtraTurnPlan">Whether the deck has a declared multi-extra-turn plan.</param>
    /// <param name="cancellationToken">Cancellation token, checked before any provider call.</param>
    /// <returns>The same result shape as <see cref="ClassifyAsync"/> for an equivalent source.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="loadedDeck"/> or its entries are null.</exception>
    /// <exception cref="InvalidOperationException">The loaded deck has no entries.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    Task<BracketClassificationResult> ClassifyLoadedDeckAsync(
        DeckSourceLoadResult loadedDeck,
        int? targetBracketNumber,
        string platform,
        string? deckName,
        bool declaredExtraTurnPlan,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The full outcome of a bracket classification request.
/// </summary>
/// <param name="Assessment">The computed Commander assessment for the deck.</param>
/// <param name="Tiers">The five bracket tier definitions from the active ruleset.</param>
/// <param name="PromptArtifact">The paste-ready prompt artifact for the requested AI platform.</param>
/// <param name="TargetBracketNumber">The user-requested target bracket, or null for classify-only runs.</param>
/// <param name="ImportWarning">Optional notice from the deck importer (e.g. a fallback path taken).</param>
public sealed record BracketClassificationResult(
    CommanderAssessment Assessment,
    IReadOnlyList<CommanderTier> Tiers,
    string PromptArtifact,
    int? TargetBracketNumber,
    string? ImportWarning);
