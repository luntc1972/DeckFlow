namespace DeckFlow.Core.CutLab;

/// <summary>Compact numeric baseline stored in Cut Lab state without carrying simulation objects.</summary>
public sealed record CutLabMetricSnapshot
{
    /// <summary>All numeric metric lines captured for the snapshot.</summary>
    public IReadOnlyList<CutLabMetricValue> Metrics { get; init; } = [];
}
