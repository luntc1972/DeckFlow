namespace DeckFlow.Core.Integration;

/// <summary>An included combo that matches a sealed package.</summary>
public sealed record SpellbookProofCandidate
{
    /// <summary>The zero-based index of the matching target.</summary>
    public required int TargetIndex { get; init; }

    /// <summary>The matching combo and its inventory details.</summary>
    public required SpellbookCombo Combo { get; init; }
}
