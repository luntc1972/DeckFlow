using DeckFlow.Core.Commander;
using DeckFlow.Web.Models;

namespace DeckFlow.Web.Services.PromptBuilders.Bracket;

/// <summary>
/// Strategy interface for building a bracket classification and optional balancer
/// prompt body targeting a specific AI platform.
/// </summary>
internal interface IBracketPromptVariant
{
    /// <summary>The AI platform this variant targets.</summary>
    AiPlatform Platform { get; }

    /// <summary>
    /// Builds the bracket classification block and, when a target bracket is supplied
    /// and the deck exceeds it, the balancer block (floor violations + starter cuts).
    /// </summary>
    /// <param name="assessment">The computed Commander assessment, including the chosen target if any.</param>
    /// <param name="deckName">Optional deck name for context labelling.</param>
    /// <param name="ruleset">The Commander ruleset used for the assessment.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rendered bracket prompt body for the target platform.</returns>
    string Build(
        CommanderAssessment assessment,
        string? deckName,
        CommanderRuleset ruleset,
        CancellationToken cancellationToken = default);
}
