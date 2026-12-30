namespace DeckFlow.Core.Goldfish;

/// <summary>Defines how the pilot samples and evaluates alternative plays.</summary>
internal sealed record GoldfishLearnSettings(int ScreeningGames = 5_000, int PracticeGames = 2_000_000,
    int PracticeSamples = 440_000, int ChoosingGames = 20_000, int ComparisonGames = 20_000)
{
    internal int Workers { get; init; } = TableThreatSettings.DefaultWorkers;
}
