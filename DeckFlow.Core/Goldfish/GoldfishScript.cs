namespace DeckFlow.Core.Goldfish;

// Deck order and rival inputs can be controlled independently in exact game tests.
/// <summary>Specifies deterministic choices for a scripted simulation.</summary>
internal sealed record GoldfishScript
{
    /// <summary>Desired counter total before redirecting a repeatable investigation to another creature.</summary>
    internal int? InvestigationCounterGoal { get; init; }
    internal bool KeepDeckOrder { get; init; }
    internal bool KeepOpeningHand { get; init; }
    internal int PlayerSeat { get; init; }
    internal GoldfishRival.Answer[][]? RivalAnswers { get; init; }
    internal Func<int, double>? RivalRoll { get; init; }
    internal int? RivalWinTurn { get; init; }
    internal Func<double>? CombatRoll { get; init; }
    internal Func<bool>? CoinFlip { get; init; }
}
