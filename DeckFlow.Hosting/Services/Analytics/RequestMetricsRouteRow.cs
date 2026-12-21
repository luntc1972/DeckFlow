namespace DeckFlow.Hosting.Analytics;

/// <summary>One aggregated row per route_key for the selected time window.</summary>
/// <param name="RouteKey">The normalized route identifier recorded by the middleware.</param>
/// <param name="Hits">Total hit count across all status classes in the window.</param>
/// <param name="UniqueIps">Distinct IP hashes seen for this route in the window.</param>
/// <param name="ErrorRate">Fraction 0–1 of requests that were errors (4xx excl. 404 + 5xx).</param>
/// <param name="HitsByDay">14-element list: index 0 = 13 days ago, index 13 = today UTC (D-18).</param>
public sealed record RequestMetricsRouteRow(
    string RouteKey,
    long Hits,
    long UniqueIps,
    double ErrorRate,
    IReadOnlyList<int> HitsByDay);
