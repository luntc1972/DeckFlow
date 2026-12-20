namespace DeckFlow.Core.CutLab;

/// <summary>Builds Cut Lab metric snapshots and proposal deltas by reusing the existing manabase engine.</summary>
public interface ICutLabSimulationService
{
    /// <summary>Builds the metric snapshot plus ancillary per-card and land-summary details for the current working list.</summary>
    /// <param name="workingList">Current working pool cards.</param>
    /// <param name="playExperience">Cut Lab play-experience label used to resolve the shared manabase mode.</param>
    /// <param name="trialsOverride">Optional simulation trial count override; null keeps the engine default.</param>
    /// <param name="poolKey">Optional precomputed pool key for the working list.</param>
    /// <param name="goals">Optional by-turn goal overrides; null keeps the seeded defaults.</param>
    /// <param name="roleOverrides">Optional per-card role overrides for simulation.</param>
    /// <param name="simRoles">Optional displayed roles to use for simulation plan flags.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<CutLabSimulationResult> BuildSnapshotResult(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        int? trialsOverride = InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CutLabSimRoles? simRoles = null,
        CancellationToken cancellationToken = default);

    /// <summary>Gets the current land count and target without computing goal probabilities.</summary>
    async Task<(int Actual, double Target)> GetLandCountsAsync(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        CancellationToken cancellationToken = default)
    {
        CutLabSimulationResult result = await BuildSnapshotResult(
            workingList, playExperience, cancellationToken: cancellationToken).ConfigureAwait(false);
        return (result.ActualLands, result.TargetLands);
    }

    /// <summary>Builds the metric snapshot for the current working list.</summary>
    /// <param name="workingList">Current working pool cards.</param>
    /// <param name="playExperience">Cut Lab play-experience label used to resolve the shared manabase mode.</param>
    /// <param name="trialsOverride">Optional simulation trial count override; null keeps the engine default.</param>
    /// <param name="poolKey">Optional precomputed pool key for the working list.</param>
    /// <param name="goals">Optional by-turn goal overrides; null keeps the seeded defaults.</param>
    /// <param name="simRoles">Optional displayed roles to use for simulation plan flags.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The projected seven-family metric snapshot.</returns>
    /// <param name="roleOverrides">Optional per-card role overrides for simulation.</param>
    Task<CutLabMetricSnapshot> BuildSnapshot(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        int? trialsOverride = InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CutLabSimRoles? simRoles = null,
        CancellationToken cancellationToken = default);

    /// <summary>Builds proposal deltas for removing a candidate card from the current working list.</summary>
    /// <param name="currentWorkingList">Current working pool cards.</param>
    /// <param name="candidateCardName">Candidate card to remove from the current working list.</param>
    /// <param name="playExperience">Cut Lab play-experience label used to resolve the shared manabase mode.</param>
    /// <param name="trialsOverride">Optional simulation trial count override; null keeps the engine default.</param>
    /// <param name="poolKey">Optional precomputed pool key for the current working list.</param>
    /// <param name="goals">Optional by-turn goal overrides; null keeps the seeded defaults.</param>
    /// <param name="simRoles">Optional displayed roles to use for simulation plan flags.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The noise-floored proposal deltas keyed to the current working list.</returns>
    /// <param name="roleOverrides">Optional per-card role overrides for simulation.</param>
    Task<CutLabProposalDeltas> ComputeProposalDeltas(
        IReadOnlyList<CutLabPoolCard> currentWorkingList,
        string candidateCardName,
        string? playExperience,
        int? trialsOverride = InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CutLabSimRoles? simRoles = null,
        CancellationToken cancellationToken = default);

    /// <summary>Default in-loop trial count for Task 103-05 delta snapshots.</summary>
    public const int InLoopTrials = 4000;
}
