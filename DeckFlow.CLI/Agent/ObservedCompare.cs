namespace DeckFlow.CLI.Agent;

/// <summary>Structured comparison of two stored decks.</summary>
/// <param name="ResolvedDeckACommander">Resolved commander of the current deck.</param>
/// <param name="ResolvedDeckBCommander">Resolved commander of the comparison deck.</param>
/// <param name="DeckACardCount">Number of cards in the current deck.</param>
/// <param name="DeckBCardCount">Number of cards in the comparison deck.</param>
/// <param name="Statistics">Numeric comparison statistics computed by the tool.</param>
public sealed record ObservedCompare(
    string? ResolvedDeckACommander,
    string? ResolvedDeckBCommander,
    int DeckACardCount,
    int DeckBCardCount,
    IReadOnlyList<ObservedCompareStatistic> Statistics);
