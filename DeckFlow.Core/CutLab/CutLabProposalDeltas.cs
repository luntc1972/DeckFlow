namespace DeckFlow.Core.CutLab;

/// <summary>All metric deltas surfaced for one proposed card cut.</summary>
public sealed record CutLabProposalDeltas
{
    /// <summary>The proposed card name.</summary>
    public string CardName { get; init; } = string.Empty;

    /// <summary>All granular deltas computed for the proposal.</summary>
    public IReadOnlyList<CutLabMetricDelta> Deltas { get; init; } = [];

    /// <summary>How many metric families changed meaningfully.</summary>
    public int ChangedFamilyCount { get; init; }
}
