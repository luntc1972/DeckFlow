namespace DeckFlow.Core.Goldfish;

/// <summary>Configures discovery, paired confirmation, and reporting thresholds for table threats.</summary>
internal sealed record TableThreatSettings(
    int DiscoveryGames = TableThreatSettings.DefaultDiscoveryGames,
    int DiscoveryFirstGame = TableThreatSettings.DefaultDiscoveryFirstGame,
    int ConfirmationPairs = 40_000,
    int ConfirmationFirstGame = 50_000_000,
    int ConfirmationRange = 1_000_000,
    int? Workers = null)
{
    internal const int DefaultDiscoveryGames = 50_000;
    internal const int DefaultDiscoveryFirstGame = 40_000_000;

    internal static int DefaultWorkers => Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
}
