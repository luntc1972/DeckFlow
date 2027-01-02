using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishAttackTransform ReadAttackTransform(JsonElement item, string card)
    {
        const string At = "attackTransform";
        Fields(item, At, "front", "frontPower", "frontToughness", "back", "backPower", "backToughness",
            "cost", "otherLegendaryBonus", "grant", "until");
        string[] front = Items(item, "front", At, (line, path) => Choice(line, path, []));
        string[] back = Items(item, "back", At, (line, path) => Choice(line, path, []));
        string mana = Text(item, "cost", At);
        int bonus = Count(item, "otherLegendaryBonus", At, 100);
        Text(item, "grant", At, "trample");
        Text(item, "until", At, "endOfTurn");
        string[] names = card.Split(" // ", StringSplitOptions.None);
        string attacker = names[0].Split(',')[0];
        string defender = names[^1].Split(',')[0];
        string text = $"Whenever {attacker} attacks, you may pay {mana}. If you do, transform ";
        var cost = GoldfishCostParser.Parse(mana);
        if (!Regex.IsMatch(mana, @"\A(?:\{[1-9][0-9]?\})?(?:\{[WUBRGC]\}){0,12}\z") || !cost.IsPayable || cost.HasX
            || names.Length != 2 || names.Any(string.IsNullOrWhiteSpace) || names[0] == names[^1]
            || front.Length == 0 || front.Distinct().Count() != front.Length
            || !(front[^1] == text + "her." || front[^1] == text + "him." || front[^1] == text + "it.")
            || back.Length != 3 || back[0] is not "Vigilance, trample" and not "Trample" and not "Vigilance"
            || back[1] != $"When this creature transforms into {names[^1]}, other legendary creatures you control get +{bonus}/+{bonus} and gain trample until end of turn."
            || back[2] != $"At the beginning of your upkeep, transform {defender}.")
        {
            Error(At, "expected a matching paid attack, legendary bonus and upkeep transformation");
        }
        return new(front, Count(item, "frontPower", At, 100), Count(item, "frontToughness", At, 100),
            back, Count(item, "backPower", At, 100), Count(item, "backToughness", At, 100), cost, bonus);
    }
}
