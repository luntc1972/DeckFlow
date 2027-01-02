using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility ReadHarnessAbility(JsonElement item, string at, string card, string line,
        CardType required, string when, string kind)
    {
        string[] common = ["requires", "line", "when", "kind"];
        switch (required, when, kind)
        {
            case (CardType.Creature, "activation", "drawAndCheckLibrary"):
                Fields(item, at, [.. common, "cost", "count", "lifeLoss", "win"]);
                Text(item, "cost", at, "{T}");
                Text(item, "win", at, "emptyLibrary");
                int count = Count(item, "count", at, 1);
                int loss = Count(item, "lifeLoss", at, 100);
                Expect($"{{T}}: You draw a card and lose {loss} life. Then if your library has no cards in it, you win the game.");
                return new(line, required, new Effect(EffectKind.DrawAndCheckLibrary, Trigger.Activation, count)
                {
                    ActivationCost = new Cost(),
                    ActivationTaps = true,
                    TriggerLifeLoss = loss,
                })
                {
                    WordingPrefix = "{T}: You draw a card and lose ",
                };
            case (CardType.Artifact, "activation", "harness"):
                Fields(item, at, [.. common, "cost", "tap", "exile"]);
                string payment = Text(item, "cost", at);
                var cost = GoldfishCostParser.Parse(payment);
                if (Flag(item, "tap", at) != true || !cost.IsPayable || cost.HasX || cost.Life != 0
                    || cost.Generic is < 1 or > 100 || cost.Symbols.Count != 1
                    || !payment.StartsWith($"{{{cost.Generic}}}", StringComparison.Ordinal)
                    || !new[] { "{W}", "{U}", "{B}", "{R}", "{G}" }.Contains(payment[(payment.IndexOf('}') + 1)..]))
                {
                    Error(at, "expected generic mana plus one colored symbol and a tap cost");
                }
                bool exile = Has(item, "exile");
                if (exile)
                {
                    Text(item, "exile", at, "creatureYouControl");
                }
                string additional = exile ? ", Exile a creature you control" : "";
                Expect($"{payment}, {{T}}{additional}: Harness {card}.");
                return new(line, required, new Effect(EffectKind.Harness, Trigger.Activation, 1)
                {
                    ActivationCost = cost,
                    ActivationTaps = true,
                    ActivationExilesCreature = exile,
                });
            case (CardType.Artifact, "upkeep", "returnToBattlefield"):
                Fields(item, at, [.. common, "ifHarnessed", "target", "count", "policy"]);
                Text(item, "target", at, "creatureInYourGraveyard");
                Text(item, "policy", at, "highestManaValue");
                _ = Count(item, "count", at, 1);
                Expect("∞ — At the beginning of your upkeep, return target creature card from your graveyard to the battlefield.");
                return Harnessed(EffectKind.ReturnCreatureCard, Trigger.TurnStart);
            case (CardType.Artifact, "endStep", "blink"):
                Fields(item, at, [.. common, "ifHarnessed", "target", "maximum", "policy"]);
                Text(item, "target", at, "otherNonlandPermanentYouControl");
                Text(item, "policy", at, "preferCreature");
                _ = Count(item, "maximum", at, 1);
                Expect("∞ — At the beginning of your end step, exile up to one other target nonland permanent you control, then return that card to the battlefield under its owner's control.");
                return Harnessed(EffectKind.BlinkOtherPermanent, Trigger.EndStep);
            default:
                return new(line, required, UnknownAbility(at));
        }

        GoldfishPrintedAbility Harnessed(EffectKind effect, Trigger trigger)
        {
            if (Flag(item, "ifHarnessed", at) != true)
            {
                Error(at + ".ifHarnessed", "expected a harnessed source");
            }
            return new(line, required, new Effect(effect, trigger, 1) { RequiresHarness = true })
            {
                WordingPrefix = "∞ — ",
            };
        }

        void Expect(string expected)
        {
            if (expected != line)
            {
                Error(at + ".line", "expected matching printed timing, cost, name and effect");
            }
        }
    }
}
