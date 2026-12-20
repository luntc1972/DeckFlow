namespace DeckFlow.Core.CutLab;

/// <summary>Input card shape for the pure Cut Lab round engine.</summary>
/// <param name="Name">Display card name.</param>
/// <param name="Quantity">Quantity in the derived working list.</param>
/// <param name="TypeLine">Resolved type line for the card.</param>
/// <param name="IsCommander"><see langword="true"/> when this card is the deck's commander.</param>
/// <param name="IsLocked"><see langword="true"/> when this card is protected from cuts.</param>
/// <param name="ManaValue">Mana value used for deterministic fallback ordering.</param>
/// <param name="IsLand"><see langword="true"/> when the card is a land.</param>
/// <param name="Roles">Assigned structural role keys for the card.</param>
/// <param name="Categories">Assigned category tags for the card.</param>
public sealed record CutLabRoundInputCard(
    string Name,
    int Quantity,
    string TypeLine,
    bool IsCommander,
    bool IsLocked,
    double ManaValue,
    bool IsLand,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Categories);
