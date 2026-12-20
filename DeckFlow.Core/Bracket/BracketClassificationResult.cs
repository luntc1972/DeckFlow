using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Bracket;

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
