namespace DeckFlow.Core.Commander;

/// <summary>Defines a Commander tier and its deck-building constraints.</summary>
public sealed class CommanderTier
{
    internal CommanderTier(
        int number,
        string name,
        string legacyName,
        string setupTurns,
        int? maxGameChangers,
        int? maxPermanentFastManaGameChangers,
        bool twoCardCombosAllowed,
        bool declaredMultiExtraTurnPlanAllowed,
        bool massLandDenialAllowed)
    {
        Number = number;
        Name = name;
        LegacyName = legacyName;
        SetupTurns = setupTurns;
        MaxGameChangers = maxGameChangers;
        MaxPermanentFastManaGameChangers = maxPermanentFastManaGameChangers;
        TwoCardCombosAllowed = twoCardCombosAllowed;
        DeclaredMultiExtraTurnPlanAllowed = declaredMultiExtraTurnPlanAllowed;
        MassLandDenialAllowed = massLandDenialAllowed;
    }

    /// <summary>Gets the stable tier number.</summary>
    public int Number { get; }

    /// <summary>Gets the label on the current scale.</summary>
    public string Name { get; }

    /// <summary>Gets the label on the previous scale.</summary>
    public string LegacyName { get; }

    /// <summary>Gets the published setup-turns text.</summary>
    public string SetupTurns { get; }

    /// <summary>Gets the Game Changer cap, or null for unlimited.</summary>
    public int? MaxGameChangers { get; }

    /// <summary>Gets the Permanent Fast Mana Game Changer cap, or null for unlimited.</summary>
    public int? MaxPermanentFastManaGameChangers { get; }

    /// <summary>Gets whether two-card combos are allowed.</summary>
    public bool TwoCardCombosAllowed { get; }

    /// <summary>Gets whether a declared multi-extra-turn plan is allowed.</summary>
    public bool DeclaredMultiExtraTurnPlanAllowed { get; }

    /// <summary>Gets whether mass land denial is allowed.</summary>
    public bool MassLandDenialAllowed { get; }
}
