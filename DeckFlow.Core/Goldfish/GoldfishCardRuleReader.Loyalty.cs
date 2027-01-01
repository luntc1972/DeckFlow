using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Operation = DeckFlow.Core.Goldfish.GoldfishLoyaltyMode.Action;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishLoyaltyMode LoyaltyMode(JsonElement item, string at)
    {
        string line = GoldfishLoyaltyMode.Normalize(Text(item, "line", at));
        var delta = Get(item, "cost");
        int cost = 0;
        if (delta.ValueKind != JsonValueKind.Number || !delta.TryGetInt32(out cost) || cost is < -100 or > 100
            || !line.StartsWith($"{(cost > 0 ? "+" : "")}{cost}: ", StringComparison.Ordinal))
        {
            Error(at + ".cost", "expected the signed printed loyalty cost between -100 and 100");
        }

        int keep = Has(item, "keepLoyalty") ? Count(item, "keepLoyalty", at, 100) : 0;
        int? maxHand = Has(item, "maxHand") ? Count(item, "maxHand", at, 100) : null;
        var action = TypedChoice<Operation>(item, "action", at, Enum.GetValues<Operation>());
        string[] common = ["line", "cost", "action", "keepLoyalty", "maxHand"];
        ManaColor[] colors = [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];
        int count = 0;
        int discard = 0;
        int power = 0;
        int toughness = 0;
        ManaColor color = ManaColor.None;
        string? subtype = null;
        switch (action)
        {
            case Operation.AddMana:
                Fields(item, at, [.. common, "color", "count"]);
                color = TypedChoice(item, "color", at, colors);
                count = Count(item, "count", at, 20);
                string symbol = color == ManaColor.Blue ? "U" : color.ToString()[..1];
                if (!line.EndsWith(": Add " + string.Concat(Enumerable.Repeat("{" + symbol + "}", count)) + ".", StringComparison.Ordinal))
                {
                    Error(at + ".line", "expected the configured amount of mana in the printed color");
                }
                break;
            case Operation.CreateProwessToken:
                Fields(item, at, [.. common, "color", "secondColor", "subtype", "power", "toughness"]);
                color = TypedChoice(item, "color", at, colors);
                string description = RuleName(color);
                if (Has(item, "secondColor"))
                {
                    var second = TypedChoice(item, "secondColor", at, colors);
                    if (color == second)
                    {
                        Error(at + ".secondColor", "expected another color");
                    }
                    color |= second;
                    description += " and " + RuleName(second);
                }
                power = Count(item, "power", at, 100);
                toughness = Count(item, "toughness", at, 100);
                subtype = Text(item, "subtype", at);
                string article = power is 8 or 11 or 18 or >= 80 and <= 89 ? "an" : "a";
                CheckBody($"Create {article} {power}/{toughness} {description} {subtype} creature token with prowess.");
                if (!Regex.IsMatch(subtype, @"\A[A-Z][a-z]{1,29}\z"))
                {
                    Error(at + ".line", "expected a matching single creature token with prowess");
                }
                break;
            case Operation.DrawDiscard:
                Fields(item, at, [.. common, "count", "discard"]);
                count = Count(item, "count", at, 10);
                discard = Count(item, "discard", at, 10);
                CheckBody($"Draw {Cards(count)}, then discard {Cards(discard)}.");
                break;
            case Operation.DrawAndGrantStorm:
                Fields(item, at, [.. common, "count"]);
                count = Count(item, "count", at, 10);
                CheckBody($"Draw {Cards(count)}. You get an emblem with \"Instant and sorcery spells you cast have storm.\"");
                break;
            case Operation.GrantDamageOnCast:
            case Operation.GrantDrawOnCast:
                Fields(item, at, [.. common, "count"]);
                count = Count(item, "count", at, action == Operation.GrantDrawOnCast ? 10 : 100);
                string instruction = action == Operation.GrantDrawOnCast ? $"draw {Cards(count)}."
                    : $"this emblem deals {count} damage to any target.";
                CheckBody($"You get an emblem with \"Whenever you cast a spell, {instruction}\"");
                break;
            case Operation.SurveilToHand:
                Fields(item, at, common);
                // The full linked instruction is a trusted bundled template, including its zone changes.
                if (!line.Contains(": Surveil 1.", StringComparison.Ordinal))
                {
                    Error(at + ".line", "expected surveil 1");
                }
                break;
        }

        return new(line, cost, action, count, discard, color, subtype, power, toughness, keep, maxHand);

        void CheckBody(string expected)
        {
            if (line[(line.IndexOf(':') + 1)..].Trim() != expected)
            {
                Error(at + ".line", "expected the exact printed action and amount");
            }
        }

        static string Cards(int number)
        {
            string[] words = ["", "a", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
            return words[number] + (number == 1 ? " card" : " cards");
        }
    }
}
