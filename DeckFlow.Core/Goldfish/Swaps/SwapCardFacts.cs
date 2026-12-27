namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Card reading, interaction and type information used to decide a swap.</summary>
public sealed record SwapCardFacts(string Name, GoldfishCardStatus Reading, IReadOnlyList<string> UnreadLines,
    bool IsTutor, bool IsUnsupportedComboPiece, InteractionCard? Interaction, bool IsLand, double ManaValue,
    string TypeLine);
