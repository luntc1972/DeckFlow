namespace DeckFlow.Core.Goldfish;

/// <summary>A comparison with a 95% interval on the paired difference.</summary>
/// <param name="Today">Today's play.</param>
/// <param name="Learned">Learned play.</param>
/// <param name="Difference">The mean paired difference.</param>
/// <param name="Low">The lower limit of the interval.</param>
/// <param name="High">The upper limit of the interval.</param>
public sealed record GoldfishLearnMetric(double? Today, double? Learned, double? Difference, double? Low, double? High);
