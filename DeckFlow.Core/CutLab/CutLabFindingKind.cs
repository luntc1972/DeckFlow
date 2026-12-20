namespace DeckFlow.Core.CutLab;

/// <summary>Kinds of structural findings Cut Lab can surface for an analyzed pool.</summary>
public enum CutLabFindingKind
{
    /// <summary>Complete deterministic evidence that distinct Oracle cards have matching semantic profiles.</summary>
    ProvenEquivalence,
    /// <summary>A mana-value bucket holds too much of the nonland pool.</summary>
    CurveCongestion,

    /// <summary>A non-role theme appears on too few cards to stand on its own.</summary>
    StrandedSubtheme,

    /// <summary>The pool carries materially more win conditions than the configured floor.</summary>
    RedundantFinishers,

    /// <summary>A role sits at or near its floor, so each member is already structurally protected.</summary>
    WeakFloorCase,

    /// <summary>A card is protected because it is part of a complete or near-combo line.</summary>
    ComboProtected,

    /// <summary>A near-combo has enough in-deck pieces to surface the missing partner.</summary>
    EnablerStarved,

    /// <summary>Three or more distinct cards fill the same role at the same exact mana value with the same primary card type, so they compete for one slot.</summary>
    FunctionalTwins,

    /// <summary>Unchecked theme support occupies enough cards to be a stranded package.</summary>
    StrandedOffPlanPackage,
}
