namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>A swap recommendation and its explanation for the player.</summary>
public sealed record SwapAnswer(SwapVerdict Verdict, IReadOnlyList<string> Reasons, IReadOnlyList<string> GivesUp,
    IReadOnlyList<string> Notes);
