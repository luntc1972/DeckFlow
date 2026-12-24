using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Describes a reading in plain words for display.</summary>
public static class GoldfishReadingDescription
{
    /// <summary>Names the card and describes the effects or outcome.</summary>
    public static string Describe(GoldfishReading reading) => $"{reading.Card}: " + (reading.Outcome switch
    {
        GoldfishReadingOutcome.NoEffectThatMatters => $"“{reading.Line}” has no effect that matters to the simulation.",
        GoldfishReadingOutcome.CannotBeExpressed => $"“{reading.Line}” cannot be expressed in the simulation.",
        _ => string.Join("; ", reading.Effects.Select(effect => Action(effect) + " " + Timing(effect))) + ".",
    });

    private static string Action(Effect effect) => effect.Kind switch
    {
        EffectKind.Draw => $"you draw {effect.Amount}",
        EffectKind.LifeGain => $"you gain {effect.Amount} life",
        EffectKind.Treasure => $"you create {effect.Amount} Treasure",
        EffectKind.OpponentLifeLoss => $"each opponent loses {effect.Amount} life",
        EffectKind.TargetOpponentLifeLoss => $"one opponent loses {effect.Amount} life",
        EffectKind.Tokens => $"you create {effect.Amount} creature tokens with {effect.TokenPower} power each",
        EffectKind.TeamPump => (effect.ExcludesSource ? "your other creatures" : "your creatures")
            + $" get +{effect.Amount} power"
            + (effect.UntilEndOfTurn ? " until end of turn" : effect.Trigger == Trigger.Continuous ? "" : " from lasting counters"),
        _ => throw new InvalidOperationException($"Unexpected reading effect {effect.Kind}."),
    };

    private static string Timing(Effect effect) => effect.Trigger switch
    {
        Trigger.Resolution => "when the spell resolves or the permanent enters",
        Trigger.TurnStart => "at your upkeep",
        Trigger.CombatStart => "at the beginning of combat on your turn",
        Trigger.EndStep => "at your end step",
        Trigger.SelfAttack => "when this creature attacks",
        Trigger.TeamAttack => "when your creatures attack",
        Trigger.SpellCast => "when you cast a spell",
        Trigger.InstantOrSorceryCast => "when you cast an instant or sorcery spell",
        Trigger.NoncreatureCast => "when you cast a noncreature spell",
        Trigger.Landfall => "when a land enters under your control",
        Trigger.Continuous => "while this permanent is on the battlefield",
        Trigger.CombatDamage => "when this creature deals combat damage to a player",
        Trigger.EntersOrAttacks => "when this creature enters or attacks",
        Trigger.CreatureDies => "when a creature you control dies",
        Trigger.OtherCreatureDies => "when another creature you control dies",
        Trigger.CreatureEnters => "when a creature enters under your control",
        Trigger.OtherCreatureEnters => "when another creature enters under your control",
        Trigger.CardDrawn => "when you draw a card",
        Trigger.SecondCardDrawn => "when you draw your second card this turn",
        Trigger.LifeGained => "when you gain life",
        Trigger.CreatureCast => "when you cast a creature spell",
        Trigger.CreatureOrSpacecraftCast => "when you cast a creature or Spacecraft spell",
        Trigger.Activation => Activation(effect),
        Trigger.OpponentLifeLost => "when an opponent loses life",
        Trigger.EntersAndUpkeep => "when this permanent enters or at your upkeep",
        Trigger.CommanderEntersOrAttacks => "when a commander you control enters or attacks",
        Trigger.FirstCharge => "when this permanent first receives charge counters that turn",
        Trigger.ClueSacrificed => "when you sacrifice a Clue",
        _ => throw new InvalidOperationException($"Unexpected reading trigger {effect.Trigger}."),
    };

    private static string Activation(Effect effect) => (effect.ActivationCost?.Generic, effect.ActivationTaps) switch
    {
        (0, true) => "when you tap this permanent",
        (int mana, true) => $"when you pay {mana} mana and tap this permanent",
        (int mana, false) => $"when you pay {mana} mana to activate this ability",
        _ => throw new InvalidOperationException("Reading activation has no cost."),
    };
}
