namespace DeckFlow.Core.Content;

/// <summary>A metric measured for a cached deck.</summary>
public sealed record CreatorDeckMetricValue
{
    /// <summary>Cached deck identifier.</summary>
    public required string DeckId { get; init; }

    /// <summary>Platform of the deck that was measured.</summary>
    public required string Platform { get; init; }

    /// <summary>Metric identifier.</summary>
    public required string Metric { get; init; }

    /// <summary>Measured value.</summary>
    public required double Value { get; init; }

    /// <summary>Time the metric was measured.</summary>
    public required DateTimeOffset MeasuredUtc { get; init; }
}
