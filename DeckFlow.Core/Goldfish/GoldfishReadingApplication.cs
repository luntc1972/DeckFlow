namespace DeckFlow.Core.Goldfish;

/// <summary>A deck with its accepted readings and any warnings about readings it could not match.</summary>
/// <param name="Deck">The resulting deck profile.</param>
/// <param name="AppliedReadings">Readings in force in the resulting profile.</param>
/// <param name="Warnings">Reasons individual readings did not match.</param>
public sealed record GoldfishReadingApplication(
    GoldfishDeck Deck, IReadOnlyList<GoldfishReading> AppliedReadings, IReadOnlyList<string> Warnings);
