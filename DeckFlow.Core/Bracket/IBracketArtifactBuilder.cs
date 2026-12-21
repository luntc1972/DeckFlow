using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Bracket;

/// <summary>
/// Renders the paste-ready bracket artifact for an AI platform from a computed assessment.
/// </summary>
public interface IBracketArtifactBuilder
{
    /// <summary>Builds the artifact body for the requested platform.</summary>
    /// <param name="platform">The AI platform key to render for (e.g. "ChatGPT"); unknown keys fall back to the default.</param>
    /// <param name="assessment">The computed Commander assessment, including the chosen target if any.</param>
    /// <param name="deckName">Optional display name for the deck used in the artifact header.</param>
    /// <param name="ruleset">The Commander ruleset used for the assessment.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rendered artifact text.</returns>
    string Build(
        string platform,
        CommanderAssessment assessment,
        string? deckName,
        CommanderRuleset ruleset,
        CancellationToken cancellationToken = default);
}
