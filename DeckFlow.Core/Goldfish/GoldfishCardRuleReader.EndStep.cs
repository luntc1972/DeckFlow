using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility EndStepDamage(JsonElement item, string at, string card, string line, CardType required, bool each)
    {
        int count = Count(item, "count", at, 100);
        string source = required switch
        {
            CardType.Artifact => "this artifact",
            CardType.Enchantment => "this enchantment",
            CardType.Creature => "this creature",
            _ => card,
        };
        string timing = each ? "At the beginning of each end step, if " : "At the beginning of your end step, if ";
        if (Has(item, "if"))
        {
            Fields(item, at, "line", "requires", "when", "kind", "count", "if");
            bool counter = Text(item, "if", at, "youPutCounterOnCreature", "planeswalkerEntered") == "youPutCounterOnCreature";
            string condition = counter ? "you put a counter on a creature" : "a planeswalker entered the battlefield under your control";
            string prefix = timing + condition + " this turn, ";
            string damage = $" deals {count} damage to each opponent.";
            if (line != prefix + source + damage && line != prefix + card + damage)
            {
                Error(at + ".line", "expected the exact turn event, timing and damage amount");
            }
            return new(line, required, new Effect(EffectKind.OpponentLifeLoss, Trigger.EndStep, count)
            {
                EachEndStep = each,
                EndStepDamage = new GoldfishEndStepDamage(Event: counter
                    ? GoldfishEndStepEvent.CreatureCounter : GoldfishEndStepEvent.PlaneswalkerEntry),
            })
            {
                WordingPrefix = prefix,
            };
        }

        Fields(item, at, "line", "requires", "when", "kind", "count", "minimumArtifactCreatureCounters");
        int minimum = Count(item, "minimumArtifactCreatureCounters", at, 100);
        string threshold = timing + "there are ";
        string end = $" or more counters among artifacts and creatures you control, {source} deals {count} damage to each opponent.";
        string named = end.Replace($", {source} deals ", $", {card} deals ", StringComparison.Ordinal);
        string word = minimum switch
        {
            1 => "one",
            2 => "two",
            3 => "three",
            4 => "four",
            5 => "five",
            6 => "six",
            7 => "seven",
            8 => "eight",
            9 => "nine",
            10 => "ten",
            20 => "twenty",
            30 => "thirty",
            _ => minimum.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        if (line != threshold + word + end && line != threshold + word + named
            && line != threshold + minimum + end && line != threshold + minimum + named)
        {
            Error(at + ".line", "expected the exact counter threshold, permanent types and damage amount");
        }
        return new(line, required, new Effect(EffectKind.OpponentLifeLoss, Trigger.EndStep, count)
        {
            EachEndStep = each,
            EndStepDamage = new GoldfishEndStepDamage(minimum),
        })
        {
            WordingPrefix = threshold,
        };
    }
}
