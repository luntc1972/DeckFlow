namespace DeckFlow.Core.Analysis.Primer;

/// <summary>
/// Summarizes grounded category counts injected into primer prompt variants.
/// </summary>
/// <param name="RampCount">Count of ramp-tagged category rows.</param>
/// <param name="DrawCount">Count of draw-tagged category rows.</param>
/// <param name="TutorCount">Count of tutor-tagged category rows.</param>
/// <param name="InteractionCount">Count of interaction or removal-tagged category rows.</param>
public sealed record CategoryDistributionSummary(
    int RampCount,
    int DrawCount,
    int TutorCount,
    int InteractionCount);
