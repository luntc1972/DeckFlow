namespace DeckFlow.Core.Commander;

/// <summary>Display labels for Commander constraints.</summary>
public static class CommanderConstraintCodeExtensions
{
    /// <summary>Returns the display label for this constraint.</summary>
    public static string ToLabel(this CommanderConstraintCode code) => code switch
    {
        CommanderConstraintCode.GameChangerTotal => "Game Changer count",
        CommanderConstraintCode.GameChangerCategoryCap => "Permanent Fast Mana",
        CommanderConstraintCode.TwoCardCombo => "two-card win combos",
        CommanderConstraintCode.MassLandDenial => "mass land denial",
        CommanderConstraintCode.DeclaredExtraTurns => "declared multi-extra-turn plan",
        _ => code.ToString()
    };
}
