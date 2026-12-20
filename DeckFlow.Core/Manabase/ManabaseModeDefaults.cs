using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Manabase;

/// <summary>Commander bracket defaults for manabase analysis modes.</summary>
public static class ManabaseModeDefaults
{
    /// <summary>Gets the Commander tier to use when the player selects a mode without specifying a tier.</summary>
    public static int GetFallbackTier(ManabaseMode mode) => mode switch
    {
        ManabaseMode.Cedh => CommanderRuleset.CedhTierNumber,
        ManabaseMode.Focused => 3,
        _ => 2,
    };
}
