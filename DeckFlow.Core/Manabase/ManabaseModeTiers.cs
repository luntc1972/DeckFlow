using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Manabase;

/// <summary>Host-neutral Commander tier fallback shared by Manabase analysis and Cut Lab floor defaults.</summary>
internal static class ManabaseModeTiers
{
    /// <summary>Gets the Commander tier to use when the player selects a mode without specifying a tier.</summary>
    internal static int GetFallbackTier(ManabaseMode mode) => mode switch
    {
        ManabaseMode.Cedh => CommanderRuleset.CedhTierNumber,
        ManabaseMode.Focused => 3,
        _ => 2,
    };
}
