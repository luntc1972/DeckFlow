using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private Cost ActivationMana(string cost, string at)
    {
        if (cost.Length is < 3 or > 4 || !int.TryParse(cost.AsSpan(1, cost.Length - 2), out int amount)
            || amount <= 0 || cost != $"{{{amount}}}")
        {
            Error(at, "expected a generic mana cost from {1} to {99}");
            amount = 0;
        }
        return new Cost { Generic = amount };
    }

    private GoldfishPrintedAbility PrintedActivation(JsonElement entry, string card)
    {
        const string At = "activation";
        bool search = Text(entry, "action", At, "draw", "searchLibrary") == "searchLibrary";
        Fields(entry, At, search
            ? ["line", "mana", "tap", "sacrificeSelf", "removeCreatureCounters", "action", "find", "to", "policy"]
            : ["line", "mana", "tap", "sacrificeSelf", "removeCreatureCounters", "action", "count", "policy"]);
        string line = Text(entry, "line", At);
        bool tap = Flag(entry, "tap", At) == true;
        bool sacrifice = Flag(entry, "sacrificeSelf", At) == true;
        int counters = Has(entry, "removeCreatureCounters") ? Count(entry, "removeCreatureCounters", At, 3) : 0;
        int? maxHand = null;
        if (Has(entry, "policy"))
        {
            var policy = Get(entry, "policy");
            Fields(policy, At + ".policy", "maxHand");
            maxHand = Count(policy, "maxHand", At + ".policy", 20);
        }

        var costs = new List<string>();
        var mana = new Cost();
        if (Has(entry, "mana"))
        {
            string printed = Text(entry, "mana", At);
            mana = ActivationMana(printed, At + ".mana");
            costs.Add(printed);
        }
        if (tap)
        {
            costs.Add("{T}");
        }
        if (sacrifice)
        {
            costs.Add(line.Contains($"Sacrifice {card}:", StringComparison.Ordinal) ? $"Sacrifice {card}" : "Sacrifice this artifact");
        }
        if (counters > 0)
        {
            costs.Add("Remove " + (counters switch { 1 => "a counter", 2 => "two counters", _ => "three counters" })
                + " from among creatures you control");
        }
        if ((!tap && counters == 0) || ((tap || sacrifice) && counters > 0))
        {
            Error(At, "expected a tap cost or removal of one to three counters from creatures you control");
        }

        int amount = 1;
        string instruction;
        GoldfishCardFilter? find = null;
        if (search)
        {
            Text(entry, "to", At, "hand");
            var filter = Get(entry, "find");
            find = Filter(filter, At + ".find", permanent: false);
            string description = find switch
            {
                { Types: CardType.None, Basic: false, Legendary: true, Subtypes: [], Alternatives: [] } => "a legendary card",
                { Types: CardType.Artifact, Basic: false, Legendary: false, Subtypes: [], Alternatives: [] } => "an artifact card",
                { Types: CardType.Creature, Basic: false, Legendary: false, Subtypes: [], Alternatives: [] } => "a creature card",
                _ => "",
            };
            if (description.Length == 0)
            {
                Error(At + ".find", "expected a legendary, artifact or creature filter");
            }
            instruction = $"Search your library for {description}, reveal that card, put it into your hand, then shuffle.";
        }
        else
        {
            amount = Count(entry, "count", At, 3);
            instruction = amount switch { 1 => "Draw a card.", 2 => "Draw two cards.", _ => "Draw three cards." };
        }

        if (line != string.Join(", ", costs) + ": " + instruction)
        {
            Error(At + ".line", "expected the exact matching costs and instruction");
        }
        return new(line, sacrifice ? CardType.Artifact : default,
            new Effect(search ? EffectKind.SearchToHand : EffectKind.Draw, Trigger.Activation, amount)
            {
                ActivationCost = mana,
                ActivationTaps = tap,
                PrintedActivation = new(counters, sacrifice, maxHand, find),
            });
    }
}
