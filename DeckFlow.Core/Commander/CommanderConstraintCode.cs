namespace DeckFlow.Core.Commander;

/// <summary>Stable identifiers for Commander tier constraint reasons.</summary>
public enum CommanderConstraintCode
{
    /// <summary>The total Game Changer count exceeds the tier's cap.</summary>
    GameChangerTotal = 1,

    /// <summary>The Game Changer count in a category exceeds the tier's cap.</summary>
    GameChangerCategoryCap = 2,

    /// <summary>The tier disallows a confirmed two-card combo.</summary>
    TwoCardCombo = 3,

    /// <summary>The tier disallows mass land denial.</summary>
    MassLandDenial = 4,

    /// <summary>The tier disallows a declared multi-extra-turn plan.</summary>
    DeclaredExtraTurns = 5,
}
