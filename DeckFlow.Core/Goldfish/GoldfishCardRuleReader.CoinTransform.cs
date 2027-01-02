using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishCoinTransform ReadCoinTransform(JsonElement item, string name)
    {
        const string At = "coinTransform";
        Fields(item, At, "line", "entry", "lossDamage", "startingLoyalty", "colors", "loyalty");
        string[] names = name.Split(" // ");
        if (names.Length != 2 || names.Any(string.IsNullOrWhiteSpace) || names[0] == names[^1])
        {
            Error(At, "expected two distinct face names");
        }
        string front = names[0].Split(',')[0];
        string back = names[^1].Split(',')[0];
        int damage = Count(item, "lossDamage", At, 100);
        int loyalty = Count(item, "startingLoyalty", At, 100);
        string line = Text(item, "line", At);
        string entry = Text(item, "entry", At);
        string lead = "Whenever you cast an instant or sorcery spell during your turn, flip a coin. "
            + $"If you lose the flip, {front} deals {damage} damage to you. If you win the flip, you may exile {front}. ";
        if (!(line == lead + "If you do, return him to the battlefield transformed under his owner's control."
            || line == lead + "If you do, return her to the battlefield transformed under her owner's control."
            || line == lead + "If you do, return it to the battlefield transformed under its owner's control."))
        {
            Error(At + ".line", "expected the exact coin flip, damage and transformed return");
        }
        string start = $"{back} enters with an additional loyalty counter on ";
        const string End = " for each instant and sorcery spell you've cast this turn.";
        if (!(entry == start + "him" + End || entry == start + "her" + End || entry == start + "it" + End))
        {
            Error(At + ".entry", "expected the exact entry instruction for this planeswalker");
        }
        var colors = Items(item, "colors", At, (color, at) => Choice(color, at, ["white", "blue", "black", "red", "green"]));
        if (colors.Distinct().Count() != colors.Length)
        {
            Error(At + ".colors", "expected distinct colors");
        }
        ManaColor mask = ManaColor.None;
        foreach (var color in colors)
        {
            if (Enum.TryParse<ManaColor>(color, ignoreCase: true, out var component))
            {
                mask |= component;
            }
        }
        var modes = Items(item, "loyalty", At, (mode, at) => LoyaltyMode(mode, at, back));
        if (modes.Select(m => m.Line).Distinct().Count() != modes.Length
            || modes.Any(m => m.Kind is not (GoldfishLoyaltyMode.Action.ReduceInstantSorceryCost
                or GoldfishLoyaltyMode.Action.DamageThenDrawIfColor)))
        {
            Error(At + ".loyalty", "expected distinct supported damage and cost reduction modes");
        }
        return new(line, entry, damage, loyalty, mask, modes);
    }
}
