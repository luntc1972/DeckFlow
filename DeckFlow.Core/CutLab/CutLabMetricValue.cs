namespace DeckFlow.Core.CutLab;

/// <summary>One numeric Cut Lab metric value captured in a baseline or working snapshot.</summary>
public sealed record CutLabMetricValue
{
    /// <summary>The granular metric identity.</summary>
    public CutLabMetricKind Kind { get; init; }

    /// <summary>The parent family this metric belongs to.</summary>
    public CutLabMetricFamily Family { get; init; }

    /// <summary>User-facing display label for this metric line.</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>Raw numeric value for this metric line.</summary>
    public double Value { get; init; }

    /// <summary>Display unit for <see cref="Value"/>.</summary>
    public CutLabMetricUnit Unit { get; init; }
}
