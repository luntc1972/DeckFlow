namespace DeckFlow.Core.CutLab;

/// <summary>A Cut Lab pool card with the role and category data the detectors consume.</summary>
/// <param name="Name">Display card name.</param>
/// <param name="ManaValue">Front-face mana value used for curve bucketing.</param>
/// <param name="IsLand">Whether the card counts as a land: a land front face or a modal DFC land back face.</param>
/// <param name="Roles">Assigned structural role keys for the card.</param>
/// <param name="Categories">Crowd-sourced category tags for the card.</param>
public sealed record CutLabAnalyzedCard(
    string Name,
    double ManaValue,
    bool IsLand,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Categories)
{
    /// <summary>
    /// Copies of this card in the pool. Defaults to 1 so existing construction sites keep compiling
    /// while structural counts still weight stacked basics and other quantity-bearing entries correctly.
    /// </summary>
    public int Quantity { get; init; } = 1;

    // Why: These members exist for the functional-twins detector (D-15). The five pre-existing
    // detectors deliberately do not read them: they have always included locked and commander cards
    // in evidence because filtering happens downstream in BuildQueue's eligibleCards filter, not
    // during finding computation. Narrowing them here would be an unplanned behavior change in the
    // cycle's highest-blast-radius phase, so it is tracked as a follow-up and left alone.
    /// <summary>
    /// Resolved Scryfall type line used to derive a primary card type. Defaults to empty so existing
    /// construction sites keep compiling; an empty type line means type unknown and consumers must
    /// treat it as ineligible rather than guessing.
    /// </summary>
    public string TypeLine { get; init; } = string.Empty;

    /// <summary>Whether the card is protected from cuts. Defaults to <see langword="false"/>.</summary>
    public bool IsLocked { get; init; }

    /// <summary>Whether the card is the resolved commander. Defaults to <see langword="false"/>.</summary>
    public bool IsCommander { get; init; }

    /// <summary>Effective roles supplied by oracle tags for this card.</summary>
    public IReadOnlyList<string> TagSourcedRoles { get; init; } = [];

    /// <summary>Complete semantic provenance required for fail-closed equivalence evaluation.</summary>
    public CutLabSemanticProfile? SemanticProfile { get; init; }
}
