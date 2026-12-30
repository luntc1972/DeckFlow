using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Groups estimates by the evidence available for their accuracy.</summary>
internal static class GoldfishApproximationAccuracy
{
    internal enum Status
    {
        Refused,
        Checked,
        Unchecked,
    }

    /// <summary>Selects the accuracy category for the supplied approximation.</summary>
    internal static Status Classify(EffectKind kind, Trigger trigger) => (kind, trigger) switch
    {
        (EffectKind.Draw or EffectKind.SourceCounter, Trigger.Landfall)
            or (EffectKind.Draw or EffectKind.Tokens or EffectKind.Treasure, Trigger.EntersAndUpkeep)
            or (EffectKind.Draw or EffectKind.Treasure, Trigger.EntersOrAttacks) => Status.Refused,
        (EffectKind.TeamPump, Trigger.Continuous)
            or (EffectKind.Tokens, Trigger.Activation or Trigger.Resolution)
            or (EffectKind.SourceCounter or EffectKind.Draw, Trigger.TurnStart)
            or (EffectKind.Draw, Trigger.Activation or Trigger.CombatDamage)
            or (EffectKind.LifeGain, Trigger.SelfAttack) => Status.Checked,
        _ => Status.Unchecked,
    };
}
