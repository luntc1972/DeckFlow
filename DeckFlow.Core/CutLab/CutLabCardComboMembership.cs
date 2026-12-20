using DeckFlow.Core.Integration;

namespace DeckFlow.Core.CutLab;

/// <summary>Per-card combo membership from Commander Spellbook.</summary>
/// <param name="CompleteCombos">Resolved complete combos that contain the card.</param>
/// <param name="NearCombos">Resolved near-combos whose in-deck cards contain the card.</param>
public sealed record CutLabCardComboMembership(
    IReadOnlyList<SpellbookCombo> CompleteCombos,
    IReadOnlyList<SpellbookAlmostCombo> NearCombos);
