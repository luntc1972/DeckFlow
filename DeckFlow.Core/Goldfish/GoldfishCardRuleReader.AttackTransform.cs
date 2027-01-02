using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishAttackTransform ReadAttackTransform(JsonElement item, string card)
    {
        const string At = "attackTransform";
        string[] front = Items(item, "front", At, (line, path) => Choice(line, path, []));
        string[] back = Items(item, "back", At, (line, path) => Choice(line, path, []));
        string mana;
        GoldfishCreatureGrant? grant;
        bool reverse;
        string? reward;
        if (Has(item, "cost"))
        {
            // The original local syntax only supported trample for other legendary creatures.
            Fields(item, At, "front", "frontPower", "frontToughness", "back", "backPower", "backToughness",
                "cost", "otherLegendaryBonus", "grant", "until");
            mana = Text(item, "cost", At);
            int bonus = Count(item, "otherLegendaryBonus", At, 100);
            Text(item, "grant", At, "trample");
            Text(item, "until", At, "endOfTurn");
            grant = new(true, bonus, GoldfishTemporaryKeyword.Trample);
            reward = GrantWording(grant, ["trample"]);
            reverse = true;
        }
        else
        {
            Fields(item, At, "front", "frontPower", "frontToughness", "back", "backPower", "backToughness",
                "onAttack", "onTransform", "onUpkeep");
            const string Attack = At + ".onAttack";
            var attack = Get(item, "onAttack");
            Fields(attack, Attack, "cost", "optional", "action");
            mana = Text(attack, "cost", Attack);
            Text(attack, "action", Attack, "transform");
            if (Flag(attack, "optional", Attack) != true)
            {
                Error(Attack + ".optional", "expected an optional payment");
            }
            grant = null;
            reward = null;
            if (Has(item, "onTransform"))
            {
                (grant, reward) = ReadCreatureGrant(Get(item, "onTransform"), At + ".onTransform");
            }
            reverse = Has(item, "onUpkeep");
            if (reverse)
            {
                var upkeep = Get(item, "onUpkeep");
                Fields(upkeep, At + ".onUpkeep", "action");
                Text(upkeep, "action", At + ".onUpkeep", "transform");
            }
        }
        string[] names = card.Split(" // ", StringSplitOptions.None);
        string attacker = names[0].Split(',')[0];
        string defender = names[^1].Split(',')[0];
        string text = $"Whenever {attacker} attacks, you may pay {mana}. If you do, transform ";
        var cost = GoldfishCostParser.Parse(mana);
        List<string> expected = [];
        if (back.Length > 0 && GoldfishAttackTransform.TryReadBackKeywords(back[0], out _))
        {
            expected.Add(back[0]);
        }
        if (reward is not null)
        {
            expected.Add($"When this creature transforms into {names[^1]}, {reward}");
        }
        if (reverse)
        {
            expected.Add($"At the beginning of your upkeep, transform {defender}.");
        }
        if (!Regex.IsMatch(mana, @"\A(?:\{[1-9][0-9]?\})?(?:\{[WUBRGC]\}){0,12}\z") || !cost.IsPayable || cost.HasX
            || names.Length != 2 || names.Any(string.IsNullOrWhiteSpace) || names[0] == names[^1]
            || front.Length == 0 || front.Distinct().Count() != front.Length
            || !(front[^1] == text + "her." || front[^1] == text + "him." || front[^1] == text + "it.")
            || !back.SequenceEqual(expected))
        {
            Error(At, "expected both faces to match the printed attack payment, granted abilities and return timing");
        }
        return new(front, Count(item, "frontPower", At, 100), Count(item, "frontToughness", At, 100),
            back, Count(item, "backPower", At, 100), Count(item, "backToughness", At, 100), cost, grant, reverse);
    }

    private (GoldfishCreatureGrant Grant, string Wording) ReadCreatureGrant(JsonElement item, string at)
    {
        Fields(item, at, "recipients", "bonus", "grant", "until");
        Text(item, "until", at, "endOfTurn");
        bool legendary = Text(item, "recipients", at, "otherCreatures", "otherLegendaryCreatures") == "otherLegendaryCreatures";
        int bonus = Has(item, "bonus") ? Count(item, "bonus", at, 100) : 0;
        string[] keywords = Has(item, "grant") ? Items(item, "grant", at, (entry, path) =>
            Choice(entry, path, ["trample", "doubleStrike", "haste", "hexproof", "indestructible"])) : [];
        if ((bonus == 0 && keywords.Length == 0) || keywords.Distinct().Count() != keywords.Length)
        {
            Error(at, "expected a bonus or distinct creature keywords");
        }
        var flags = GoldfishTemporaryKeyword.None;
        for (int i = 0; i < keywords.Length; i++)
        {
            if (Enum.TryParse<GoldfishTemporaryKeyword>(keywords[i], ignoreCase: true, out var keyword))
            {
                flags |= keyword;
            }
            if (keywords[i] == "doubleStrike")
            {
                keywords[i] = "double strike";
            }
        }
        var grant = new GoldfishCreatureGrant(legendary, bonus, flags);
        return (grant, GrantWording(grant, keywords));
    }

    private static string GrantWording(GoldfishCreatureGrant grant, string[] keywords)
    {
        string recipients = grant.LegendaryOnly ? "other legendary creatures" : "other creatures";
        string instruction = grant.Bonus > 0 ? $"get +{grant.Bonus}/+{grant.Bonus}" : "";
        if (keywords.Length > 0)
        {
            string list = keywords.Length <= 2 ? string.Join(" and ", keywords)
                : string.Join(", ", keywords[..^1]) + ", and " + keywords[^1];
            instruction += (grant.Bonus > 0 ? " and " : "") + "gain " + list;
        }
        return $"{recipients} you control {instruction} until end of turn.";
    }
}
