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

    private GoldfishPrintedAbility PrintedActivation(JsonElement entry, string card, string at = "activation",
        CardType required = default, bool legacy = false)
    {
        bool nested = required != default;
        bool search = !nested && Text(entry, "action", at, "draw", "searchLibrary") == "searchLibrary";
        if (legacy)
        {
            Fields(entry, at, "line", "requires", "when", "kind", "cost", "count", "lifeLoss", "win");
            Text(entry, "cost", at, "{T}");
        }
        else
        {
            string[] header = nested ? ["requires", "when", "kind"] : ["action"];
            string[] costFields = [.. header, "line", "mana", "tap", "sacrificeSelf", "removeCreatureCounters", "policy"];
            Fields(entry, at, search ? [.. costFields, "find", "to"] : [.. costFields, "count", "lifeLoss", "win"]);
        }
        string line = Text(entry, "line", at);
        bool tap = legacy || Flag(entry, "tap", at) == true;
        bool sacrifice = Flag(entry, "sacrificeSelf", at) == true;
        int counters = Has(entry, "removeCreatureCounters") ? Count(entry, "removeCreatureCounters", at, 3) : 0;
        int? maxHand = null;
        if (Has(entry, "policy"))
        {
            var policy = Get(entry, "policy");
            Fields(policy, at + ".policy", "maxHand");
            maxHand = Count(policy, "maxHand", at + ".policy", 20);
        }

        var costs = new List<string>();
        var mana = new Cost();
        if (Has(entry, "mana"))
        {
            string printed = Text(entry, "mana", at);
            mana = ActivationMana(printed, at + ".mana");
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
            Error(at, "expected a tap cost or removal of one to three counters from creatures you control");
        }

        string prefix = string.Join(", ", costs) + ": ";
        int amount = 1;
        int loss = 0;
        bool win = false;
        string instruction;
        GoldfishCardFilter? find = null;
        if (search)
        {
            Text(entry, "to", at, "hand");
            var filter = Get(entry, "find");
            find = Filter(filter, at + ".find", permanent: false);
            string description = find switch
            {
                { Types: CardType.None, Basic: false, Legendary: true, Subtypes: [], Alternatives: [] } => "a legendary card",
                { Types: CardType.Artifact, Basic: false, Legendary: false, Subtypes: [], Alternatives: [] } => "an artifact card",
                { Types: CardType.Creature, Basic: false, Legendary: false, Subtypes: [], Alternatives: [] } => "a creature card",
                _ => "",
            };
            if (description.Length == 0)
            {
                Error(at + ".find", "expected a legendary, artifact or creature filter");
            }
            instruction = $"Search your library for {description}, reveal that card, put it into your hand, then shuffle.";
        }
        else
        {
            amount = Count(entry, "count", at, legacy ? 1 : 3);
            loss = legacy || Has(entry, "lifeLoss") ? Count(entry, "lifeLoss", at, 100) : 0;
            win = legacy || Has(entry, "win");
            if (win)
            {
                Text(entry, "win", at, "emptyLibrary");
            }
            string cards = amount switch { 1 => "a card", 2 => "two cards", _ => "three cards" };
            prefix += legacy || line.StartsWith(prefix + "You draw ", StringComparison.Ordinal) ? "You draw " : "Draw ";
            instruction = loss > 0 ? $"{cards} and lose {loss} life." : $"{cards}.";
            if (win)
            {
                instruction += " Then if your library has no cards in it, you win the game.";
            }
        }

        if (line != prefix + instruction)
        {
            Error(at + ".line", "expected the exact matching costs and instruction");
        }
        return new(line, sacrifice ? required | CardType.Artifact : required,
            new Effect(search ? EffectKind.SearchToHand : EffectKind.Draw, Trigger.Activation, amount)
            {
                ActivationCost = mana,
                ActivationTaps = tap,
                PrintedActivation = new(counters, sacrifice, maxHand, find),
                DrawLifeLoss = loss,
                WinIfLibraryEmpty = win,
            })
        {
            WordingPrefix = nested ? prefix : null,
        };
    }
}
