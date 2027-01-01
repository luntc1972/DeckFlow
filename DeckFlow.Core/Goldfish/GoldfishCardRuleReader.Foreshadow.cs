using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility Foreshadow(JsonElement item, string at, string card, string line, CardType required,
        string kind)
    {
        if (required != CardType.Enchantment)
        {
            Error(at + ".requires", "expected an enchantment");
        }

        string[] common = ["line", "requires", "when", "kind"];
        if (kind == "addSourceCounters")
        {
            Fields(item, at, [.. common, "counter", "count"]);
            Text(item, "when", at, "cardDrawn");
            int count = Counters(item, at);
            return Bind($"Whenever you draw a card, put {Payment(count)} on this enchantment.",
                new Effect(EffectKind.ForeshadowCounter, Trigger.CardDrawn, count));
        }

        Fields(item, at, [.. common, "cost", "color", "power", "toughness", "subtype"]);
        Text(item, "when", at, "activation");
        var cost = Get(item, "cost");
        Fields(cost, at + ".cost", "counter", "count");
        int amount = Counters(cost, at + ".cost");
        var color = TypedChoice<ManaColor>(item, "color", at,
            [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green]);
        int power = Count(item, "power", at, 100);
        int toughness = Count(item, "toughness", at, 100);
        string subtype = Text(item, "subtype", at);
        if (!Regex.IsMatch(subtype, @"\A[A-Z][a-z]{1,29}(?:-[A-Z][a-z]{1,29})?\z"))
        {
            Error(at + ".subtype", "expected one creature subtype");
        }

        string article = power is 8 or 11 or 18 or >= 80 and <= 89 ? "an" : "a";
        string create = $"Create {article} {power}/{toughness} {RuleName(color)} {subtype} creature token.";
        return Bind($"Remove {Payment(amount)} from this enchantment: {create}",
            new Effect(EffectKind.Tokens, Trigger.Activation, 1, TokenPower: power)
            {
                Toughness = toughness,
                TokenSubtypes = subtype,
                TokenColors = color,
                ActivationCost = new Cost(),
                ActivationForeshadowCost = amount,
            });

        int Counters(JsonElement value, string path)
        {
            Text(value, "counter", path, "foreshadow");
            return Count(value, "count", path, 10);
        }

        static string Payment(int count)
        {
            string[] words = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
            return count == 1 ? "a foreshadow counter" : $"{words[count]} foreshadow counters";
        }

        GoldfishPrintedAbility Bind(string printed, Effect effect)
        {
            string named = printed.Replace("this enchantment", card, StringComparison.Ordinal);
            if (line != printed && line != named)
            {
                Error(at + ".line", "expected the source, counters and token to match the complete printed line");
            }
            return new(line, required, effect) { AlternateLine = line == printed ? named : printed };
        }
    }
}
