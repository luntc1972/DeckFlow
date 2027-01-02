using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishCounterTransform ReadCounterTransform(JsonElement item, string name)
    {
        const string At = "counterTransform";
        string[] faces = name.Split(" // ");
        if (faces.Length != 2 || faces.Any(string.IsNullOrWhiteSpace))
        {
            Error("card", "expected two face names");
            faces = ["", ""];
        }

        Fields(item, At, "mana", "line", "when", "minimumManaSpent", "count", "transformAt", "back");
        const string ManaPath = At + ".mana";
        var mana = Get(item, "mana");
        Fields(mana, ManaPath, "line", "colors", "spend");
        Text(mana, "spend", ManaPath, "noncreatureSpell");
        var colors = TransformColors(mana, ManaPath);
        string pips = string.Join(" or ", colors.Select(ManaPip));
        string manaLine = Text(mana, "line", ManaPath,
            $"{{T}}: Add {pips}. Spend this mana only to cast a noncreature spell.");

        Text(item, "when", At, "castNoncreature");
        string[] words = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
        int minimum = Count(item, "minimumManaSpent", At, 10);
        int count = Count(item, "count", At, 10);
        int threshold = Count(item, "transformAt", At, 10);
        string counters = count == 1 ? "a +1/+1 counter" : $"{words[count]} +1/+1 counters";
        string line = Text(item, "line", At,
            $"Whenever you cast a noncreature spell, if at least {words[minimum]} mana was spent to cast it, put {counters} on {faces[0]}. Then if it has {words[threshold]} or more +1/+1 counters on it, transform it.");

        const string BackPath = At + ".back";
        var back = Get(item, "back");
        Fields(back, BackPath, "line", "when", "effect", "amount", "colors", "abilityWord");
        Text(back, "when", BackPath, "attacks");
        Text(back, "effect", BackPath, "damageEachOpponent");
        Text(back, "amount", BackPath, "noncreatureNonlandCardsInGraveyard");
        var backColors = TransformColors(back, BackPath);
        string attack = $"Whenever {faces[1]} attacks, it deals X damage to each opponent, where X is the number of noncreature, nonland cards in your graveyard.";
        if (Has(back, "abilityWord"))
        {
            string label = Text(back, "abilityWord", BackPath);
            if (label.Length > 32 || !label.All(char.IsLetter))
            {
                Error(BackPath + ".abilityWord", "expected a single ability word");
            }
            attack = label + " — " + attack;
        }
        string attackLine = Text(back, "line", BackPath, attack);
        return new(manaLine, line, attackLine, colors.Aggregate((x, y) => x | y),
            backColors.Aggregate((x, y) => x | y), minimum, count, threshold);
    }

    private ManaColor[] TransformColors(JsonElement item, string at)
    {
        var colors = Items(item, "colors", at, (entry, path) =>
        {
            string name = Choice(entry, path, ["white", "blue", "black", "red", "green"]);
            return Enum.TryParse<ManaColor>(name, ignoreCase: true, out var color) ? color : ManaColor.None;
        });
        if (colors.Length is < 1 or > 2 || colors.Distinct().Count() != colors.Length)
        {
            Error(at + ".colors", "expected one or two different colors");
            return [ManaColor.None];
        }
        return colors;
    }
}
