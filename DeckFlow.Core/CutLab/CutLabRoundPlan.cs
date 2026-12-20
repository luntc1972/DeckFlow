namespace DeckFlow.Core.CutLab;

/// <summary>Deterministic ordered plan for the current cut rounds.</summary>
public sealed record CutLabRoundPlan
{
    /// <summary>Ordered proposal queue across the active rounds and second-pass loop.</summary>
    public required IReadOnlyList<CutLabRoundQueueItem> Queue { get; init; }

    /// <summary>The next single proposal to present, or <see langword="null"/> when already at target.</summary>
    public CutLabRoundQueueItem? NextProposal { get; init; }

    /// <summary>Whether checked commander theme data was available for round copy.</summary>
    public bool CheckedCommanderThemesAvailable { get; init; }

    /// <summary>Cards still needing to be cut to reach 100, clamped at zero.</summary>
    public required int CardsRemainingToTarget { get; init; }

    /// <summary>Read-only advisory list for locked-card overshoot states, when applicable.</summary>
    public CutLabLockedOvershootAdvisory? LockedOvershootAdvisory { get; init; }
}
