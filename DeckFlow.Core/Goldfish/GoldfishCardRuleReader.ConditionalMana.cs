using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    internal sealed record ConditionalManaAbility(string Line, CardType Requires, ManaCondition Condition,
        int MinimumArtifacts = 0, string? Alternative = null);

    private ConditionalManaAbility ReadConditionalMana(JsonElement item)
    {
        const string At = "conditionalMana";
        var condition = TypedChoice(item, "condition", At,
            new[] { ManaCondition.LegendaryColors, ManaCondition.MinimumArtifacts, ManaCondition.LegendarySpell });
        string[] allowed = condition switch
        {
            ManaCondition.MinimumArtifacts => ["line", "requires", "tap", "amount", "condition", "count"],
            ManaCondition.LegendarySpell => ["line", "requires", "tap", "amount", "condition", "alternative", "uncounterable"],
            _ => ["line", "requires", "tap", "amount", "condition"],
        };
        Fields(item, At, allowed);
        var source = TypedChoice(item, "requires", At, new[] { CardType.Artifact, CardType.Creature });
        if (Flag(item, "tap", At) != true)
        {
            Error(At + ".tap", "expected true");
        }
        Count(item, "amount", At, 1);
        string line = Text(item, "line", At);
        const string AddMana = "{T}: Add one mana of any color";
        switch (condition)
        {
            case ManaCondition.MinimumArtifacts:
                int count = Count(item, "count", At, 100);
                var printed = Regex.Match(line,
                    @"\A(?:Metalcraft — )?\{T\}: Add one mana of any color\. Activate only if you control (two|three|four|five|six|seven|eight|nine|ten|[1-9][0-9]?) or more artifacts\.\z");
                if (!printed.Success || GoldfishOracle.Count(printed.Groups[1].Value) != count)
                {
                    Error(At + ".line", "expected the configured artifact threshold");
                }
                return new(line, source, condition, MinimumArtifacts: count);
            case ManaCondition.LegendarySpell:
                if (Flag(item, "uncounterable", At) != true)
                {
                    Error(At + ".uncounterable", "expected true");
                }
                if (line != AddMana + ". Spend this mana only to cast a legendary spell, and that spell can't be countered.")
                {
                    Error(At + ".line", "expected a protected legendary spell payment");
                }
                return new(line, source, condition, Alternative: Text(item, "alternative", At, "{T}: Add {C}."));
            default:
                if (line != AddMana + " among legendary creatures and planeswalkers you control.")
                {
                    Error(At + ".line", "expected mana among legendary creature and planeswalker colors");
                }
                return new(line, source, condition);
        }
    }
}
