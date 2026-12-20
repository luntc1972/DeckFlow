namespace DeckFlow.Core.CutLab;

/// <summary>Per-card evidence attached to a structural finding.</summary>
/// <param name="CardName">Display card name.</param>
/// <param name="ManaValue">Card mana value when the finding needs it, otherwise null.</param>
/// <param name="BadgeState">Optional combo badge state for combo-protected evidence.</param>
public sealed record CutLabFindingEvidence(string CardName, double? ManaValue, ComboBadgeState? BadgeState = null);
