namespace DeckFlow.Core.CutLab;

/// <summary>Builds the plan-affinity map shared by every Cut Lab engine entry point.</summary>
public interface ICutLabPlanAffinityFactory
{
    /// <summary>
    /// Builds the plan-affinity map for the current pool, fetching bounded validated EDHREC theme
    /// memberships as needed.
    /// </summary>
    /// <param name="planProfile">The user's checked plan profile, or <see langword="null"/>.</param>
    /// <param name="analyzedCards">The analyzed pool to resolve affinity for.</param>
    /// <param name="commanderNames">Resolved commander names for the current session.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<CutLabPlanAffinityFactoryResult> BuildAsync(
        CutLabPlanProfile? planProfile,
        IReadOnlyList<CutLabAnalyzedCard> analyzedCards,
        IReadOnlyList<string> commanderNames,
        CancellationToken cancellationToken = default);
}
