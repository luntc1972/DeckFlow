using DeckFlow.Core.Bracket;
using DeckFlow.Core.Commander;
using DeckFlow.Web.Models;

namespace DeckFlow.Web.Services.PromptBuilders.Bracket;

/// <summary>
/// Dispatches bracket prompt construction to the registered <see cref="IBracketPromptVariant"/>
/// for the requested <see cref="AiPlatform"/>. Falls back to <see cref="AiPlatform.Default"/> when
/// an unrecognised platform is supplied.
/// </summary>
internal sealed class BracketPromptVariantRegistry : IBracketArtifactBuilder
{
    private readonly IReadOnlyDictionary<AiPlatform, IBracketPromptVariant> _variants;

    /// <summary>
    /// Initialises the registry from the DI-provided set of variants.
    /// Each variant's <see cref="IBracketPromptVariant.Platform"/> becomes the dispatch key.
    /// </summary>
    /// <param name="variants">All registered <see cref="IBracketPromptVariant"/> implementations.</param>
    public BracketPromptVariantRegistry(IEnumerable<IBracketPromptVariant> variants)
    {
        ArgumentNullException.ThrowIfNull(variants);
        _variants = variants.ToDictionary(v => v.Platform);
    }

    /// <summary>
    /// Builds the bracket classification (and optional balancer) prompt for the given platform,
    /// delegating to the matching variant. Falls back to <see cref="AiPlatform.Default"/> if
    /// <paramref name="platform"/> is not registered.
    /// </summary>
    /// <param name="platform">AI platform to render for.</param>
    /// <param name="assessment">The computed Commander assessment, including the chosen target if any.</param>
    /// <param name="deckName">Optional deck name for context labelling.</param>
    /// <param name="ruleset">The Commander ruleset used for the assessment.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rendered bracket prompt body for the target platform.</returns>
    public string Build(
        AiPlatform platform,
        CommanderAssessment assessment,
        string? deckName,
        CommanderRuleset ruleset,
        CancellationToken cancellationToken = default)
    {
        var variant = _variants.TryGetValue(platform, out var found)
            ? found
            : _variants[AiPlatform.Default];
        return variant.Build(assessment, deckName, ruleset, cancellationToken);
    }

    /// <inheritdoc />
    // Why: Core hands over the raw platform key; Web owns normalizing it to an AiPlatform.
    string IBracketArtifactBuilder.Build(
        string platform,
        CommanderAssessment assessment,
        string? deckName,
        CommanderRuleset ruleset,
        CancellationToken cancellationToken) =>
        Build(AiPlatform.Normalize(platform), assessment, deckName, ruleset, cancellationToken);
}
