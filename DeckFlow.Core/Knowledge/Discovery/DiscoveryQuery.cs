namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>Filters for discovering commander-legal cards.</summary>
public sealed record DiscoveryQuery(
    IReadOnlyList<string> ColorIdentity,
    string? RoleKey,
    double? MinManaValue,
    double? MaxManaValue,
    string? TypeLine,
    string? OracleText)
{
    /// <summary>Gets whether the current type filter includes lands.</summary>
    public bool IncludesLands => string.Equals(TypeLine, "land", StringComparison.OrdinalIgnoreCase);
}
