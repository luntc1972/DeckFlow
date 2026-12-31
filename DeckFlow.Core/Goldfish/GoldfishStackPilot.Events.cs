using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishStackPilot
{
    private int _emptyDraws;

    private static readonly Effect SheoldredLoss = new(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentDrawsCard, 2);

    private static bool SupportsSheoldred(GoldfishCard card) =>
        card is { Name: "Sheoldred, the Apocalypse", IsCreature: true, Rules.Count: 0 }
        && card.OracleText == "Deathtouch\nWhenever you draw a card, you gain 2 life.\nWhenever an opponent draws a card, they lose 2 life."
        && card.Effects is
        [
        { Kind: EffectKind.Deathtouch, Trigger: Trigger.Continuous },
        { Kind: EffectKind.LifeGain, Trigger: Trigger.CardDrawn, Amount: 2 }
        ];

    private static bool SupportsEventRules(GoldfishCard card)
    {
        if (!card.IsPermanent || card.Rules.Count == 0 || card.Effects.Count != 0)
        {
            return false;
        }

        foreach (string line in card.OracleText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line == "Flash" || card.Station is not null && (line.StartsWith("Station (", StringComparison.Ordinal)
                || line.EndsWith("+ | Flying", StringComparison.Ordinal)))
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

    internal void CaptureOpponentDraw(GoldfishPlayer owner, TableGame.Seat rival, int count)
    {
        foreach (var source in owner.Board)
        {
            if (source.Removed || source.Land || source.Card.Name != "Sheoldred, the Apocalypse")
            {
                continue;
            }
            for (int i = 0; i < count && !_stack.Stopped; i++)
            {
                Capture(owner, new Item(source.Id, Source: source, Effect: SheoldredLoss, Caster: rival.Position));
            }
        }
    }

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
