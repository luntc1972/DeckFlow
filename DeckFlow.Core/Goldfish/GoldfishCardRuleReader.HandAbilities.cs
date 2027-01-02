using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility HandAbility(JsonElement item, string at, string card, string line,
        CardType required, string when, string kind)
    {
        string[] keys = ["line", "requires", "when", "kind"];
        CardType type = kind is "storeCounters" or "moveCounters" ? CardType.Artifact : CardType.Enchantment;
        if (required != type)
        {
            Error(at + ".requires", $"expected {type} for this ability");
        }
        switch (when, kind)
        {
            case ("continuous", "noMaximumHandSize"):
                Fields(item, at, keys);
                return Read("You have no maximum hand size.", new(EffectKind.NoMaximumHandSize, Trigger.Continuous, 1));
            case ("activation", "gainLevel"):
                {
                    Fields(item, at, [.. keys, "level", "cost"]);
                    int level = Count(item, "level", at, 10);
                    string printed = Text(item, "cost", at);
                    var cost = GoldfishCostParser.Parse(printed);
                    if (level < 2 || !cost.IsPayable || cost.HasX
                        || !Regex.IsMatch(printed, @"\A(?:\{(?:0|[1-9][0-9]?)\})?(?:\{[WUBRGC]\}){0,12}\z"))
                    {
                        Error(at, "expected a printed mana cost and level 2 or higher");
                    }
                    return Read($"{printed}: Level {level}", new(EffectKind.GainLevel, Trigger.Activation, level) { LevelCost = cost });
                }
            case ("classLevel", "draw"):
                {
                    Fields(item, at, [.. keys, "level", "count"]);
                    int level = Count(item, "level", at, 10);
                    int count = Count(item, "count", at, 4);
                    string cards = count switch { 1 => "a card", 2 => "two cards", 3 => "three cards", _ => "four cards" };
                    return Read($"When this Class becomes level {level}, draw {cards}.",
                        new(EffectKind.Draw, Trigger.ClassLevel, count) { RequiredClassLevel = level });
                }
            case ("cardDrawn", "targetCreatureCounter"):
                {
                    Fields(item, at, [.. keys, "level", "count"]);
                    int level = Count(item, "level", at, 10);
                    int count = Count(item, "count", at, 1);
                    return Read("Whenever you draw a card, put a +1/+1 counter on target creature you control.",
                        new(EffectKind.DrawCounters, Trigger.CardDrawn, count) { RequiredClassLevel = level });
                }
            case ("combatStart", "extraDrawCounters"):
                Fields(item, at, [.. keys, "after"]);
                return Read("At the beginning of combat on your turn, if you've drawn more than one card this turn, put X +1/+1 counters on target creature you control, where X is the number of cards you've drawn this turn minus one.",
                    new(EffectKind.ExtraDrawCounters, Trigger.CombatStart, Count(item, "after", at, 1)));
            case ("creatureLeaves", "storeCounters"):
                Fields(item, at, keys);
                return Read($"Whenever a creature you control leaves the battlefield, if it had counters on it, put those counters on {card}.",
                    new(EffectKind.StoreCounters, Trigger.Continuous, 1));
            case ("combatStart", "moveCounters"):
                Fields(item, at, keys);
                return Read($"At the beginning of combat on your turn, if {card} has counters on it, you may move all counters from {card} onto target creature.",
                    new(EffectKind.MoveCounters, Trigger.CombatStart, 1));
            default:
                return new(line, required, UnknownAbility(at));
        }

        GoldfishPrintedAbility Read(string expected, Effect effect)
        {
            if (line != expected)
            {
                Error(at + ".line", "expected the matching printed ability");
            }
            return new(line, required, effect);
        }
    }

    private void ValidateLevels(GoldfishPrintedAbility[] abilities)
    {
        int level = 1;
        foreach (var ability in abilities)
        {
            if (ability.Effect.Kind == EffectKind.GainLevel && ability.Effect.Amount != ++level)
            {
                Error("abilities", "expected successive Class levels starting at level 2");
            }
            if (ability.Effect.RequiredClassLevel > 0 && (level < 2 || ability.Effect.RequiredClassLevel != level))
            {
                Error("abilities", "expected the ability immediately under its printed Class level");
            }
        }
    }
}
