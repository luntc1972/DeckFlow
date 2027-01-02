using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishStackPilot
{
    private int _emptyDraws;

    // A scripted creature must account for every printed line with its own exact, unmodified effect.
    private static bool SupportsDrawLoss(GoldfishCard card)
    {
        if (card is not { IsCreature: true, IsPermanent: true, Types: CardType.Creature, Rules.Count: 0, ClauseLine: int clause }
            || card.ReadingStatus != GoldfishCardStatus.Full || (uint)clause >= (uint)card.Lines.Count
            || card.Effects.Count != card.Lines.Count || card.EffectLineIndexes.Count != card.Lines.Count)
        {
            return false;
        }
        string[] printed = card.OracleText.Split('\n');
        if (printed.Length != card.Lines.Count)
        {
            return false;
        }
        for (int i = 0; i < printed.Length; i++)
        {
            var effect = card.Effects[i];
            if (card.EffectLineIndexes[i] != i || card.Lines[i].Text != printed[i] || effect.Amount <= 0
                || effect != new Effect(effect.Kind, effect.Trigger, effect.Amount))
            {
                return false;
            }
            string? expected = (effect.Kind, effect.Trigger) switch
            {
                (EffectKind.TargetOpponentLifeLoss, Trigger.OpponentDrawsCard) when i == clause =>
                    $"Whenever an opponent draws a card, they lose {effect.Amount} life.",
                (EffectKind.LifeGain, Trigger.CardDrawn) when i != clause =>
                    $"Whenever you draw a card, you gain {effect.Amount} life.",
                (EffectKind.Deathtouch, Trigger.Continuous) when i != clause && effect.Amount == 1 => "Deathtouch",
                _ => null,
            };
            if (printed[i] != expected)
            {
                return false;
            }
        }
        return true;
    }

    private static bool SupportsEventRules(GoldfishCard card)
    {
        if (!card.IsPermanent || card.Rules.Count == 0 || card.Effects.Count != 0)
        {
            return false;
        }

        foreach (string line in card.OracleText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (GoldfishCardRules.Default.StackAbilities.SupportsEventKeyword(card, line))
            {
                continue;
            }
            if (!card.Rules.Any(rule => rule.Line == GoldfishCardProfiler.RuleLine(line)))
            {
                return false;
            }
        }
        foreach (var rule in card.Rules)
        {
            if (rule.When == GoldfishRuleEvent.Continuous && card.Station is not null
                && rule.Actions is [{ Action: GoldfishOperation.GrantIndestructible }])
            {
                continue;
            }
            if (rule.When is not (GoldfishRuleEvent.Enters or GoldfishRuleEvent.OtherCreatureEnters
                or GoldfishRuleEvent.OpponentSearchesLibrary or GoldfishRuleEvent.OpponentDrawsSecondCard))
            {
                return false;
            }
            foreach (var action in rule.Actions)
            {
                if (action is { Action: GoldfishOperation.GainLife, Effect.Kind: EffectKind.LifeGain }
                    or { Action: GoldfishOperation.Draw, Effect.Kind: EffectKind.Draw })
                {
                    continue;
                }
                if (rule.When == GoldfishRuleEvent.Enters
                    && action is { Action: GoldfishOperation.SearchLibrary, Find: not null, To: "hand", Effect: null })
                {
                    continue;
                }
                if (rule.When == GoldfishRuleEvent.OpponentSearchesLibrary && card.IsCreature
                    && action is { Action: GoldfishOperation.AddSourceCounters, Counter: GoldfishSourceCounter.Power, Count: > 0, Effect: null })
                {
                    continue;
                }
                if (rule.When == GoldfishRuleEvent.OpponentDrawsSecondCard
                    && action is { Action: GoldfishOperation.CreateToken, Resource: GoldfishTokenType.Treasure, Effect: null })
                {
                    continue;
                }
                return false;
            }
        }
        return true;
    }

    internal void ObserveEmptyDraw(int position)
    {
        RequireActiveAction();
        _emptyDraws |= 1 << position;
    }

    internal void CaptureAbility(GoldfishPlayer owner, GoldfishPlayer.Permanent source, GoldfishCardRule rule) =>
        Capture(owner, new Item(source.Id, Source: source, Rule: rule));

    // One printed ability occupies one frame. Any resulting draw, life or search triggers wait for its completion.
    private static void ResolveAbility(GoldfishPlayer owner, GoldfishPlayer.Permanent source, GoldfishCardRule rule)
    {
        if (rule.When == GoldfishRuleEvent.CastSpell)
        {
            owner.ResolveCastRule(source, rule);
            return;
        }
        foreach (var action in rule.Actions)
        {
            if (action.Choice == "decline")
            {
                continue;
            }
            if (rule.When == GoldfishRuleEvent.Enters)
            {
                owner.ResolveEntryAction(source, action);
            }
            else
            {
                owner.ResolveRuleAction(source, action, 1);
            }
        }
    }
}
