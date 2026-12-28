namespace DeckFlow.Core.Manabase;

/// <summary>A paired endpoint's complete success, failure and unscored cross-tabulation.</summary>
public sealed record CommanderGoalPairedCounts(
    int BothSucceeded,
    int LeftSucceededRightFailed,
    int LeftFailedRightSucceeded,
    int BothFailed,
    int LeftSucceededRightUnscored,
    int LeftFailedRightUnscored,
    int LeftUnscoredRightSucceeded,
    int LeftUnscoredRightFailed,
    int BothUnscored)
{
    /// <summary>All trial pairs, including games with unscored outcomes.</summary>
    public int Trials => BothSucceeded + LeftSucceededRightFailed + LeftFailedRightSucceeded + BothFailed
        + LeftSucceededRightUnscored + LeftFailedRightUnscored + LeftUnscoredRightSucceeded
        + LeftUnscoredRightFailed + BothUnscored;

    /// <summary>Smallest possible right-minus-left difference in percentage points.</summary>
    public double DifferenceLowerBoundPoints => 100.0 * (LeftFailedRightSucceeded - LeftSucceededRightFailed
        - LeftSucceededRightUnscored - LeftUnscoredRightFailed - BothUnscored) / Trials;

    /// <summary>Largest possible right-minus-left difference in percentage points.</summary>
    public double DifferenceUpperBoundPoints => 100.0 * (LeftFailedRightSucceeded - LeftSucceededRightFailed
        + LeftFailedRightUnscored + LeftUnscoredRightSucceeded + BothUnscored) / Trials;
}
