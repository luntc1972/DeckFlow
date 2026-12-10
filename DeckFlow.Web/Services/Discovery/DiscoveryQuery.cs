namespace DeckFlow.Web.Services.Discovery;

/// <summary>Filters for discovering commander-legal cards.</summary>
public sealed record DiscoveryQuery(
    IReadOnlyList<string> ColorIdentity,
    string? RoleKey,
    double? MinManaValue,
    double? MaxManaValue,
    string? TypeLine,
    string? OracleText)
{
    public bool IncludesLands { get; } = string.Equals(TypeLine, "land", StringComparison.OrdinalIgnoreCase);
}
