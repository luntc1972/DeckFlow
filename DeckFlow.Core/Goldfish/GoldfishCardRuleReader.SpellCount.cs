using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility SpellCountAbility(JsonElement item, string at, string card,
        string line, CardType required, string when, string kind)
    {
        if (required != CardType.Creature)
        {
            Error(at + ".requires", "expected a creature");
        }
        void CheckLine(string expected)
        {
            if (line != expected)
            {
                Error(at + ".line", "ability does not match its printed instruction");
            }
        }

        if (when == "manaAbility" && kind == "powerMana")
        {
            Fields(item, at, "line", "requires", "when", "kind", "cost", "colors", "limit", "during");
            Text(item, "cost", at, "{0}");
            Text(item, "during", at, "yourTurn");
            Count(item, "limit", at, 1);
            var colors = Items(item, "colors", at, (value, where) =>
                Choice(value, where, ["white", "blue", "black", "red", "green"]));
            ManaColor output = ManaColor.None;
            if (colors.Length != 2 || colors[0] == colors[1]
                || !Enum.TryParse<ManaColor>(colors[0], true, out var first)
                || !Enum.TryParse<ManaColor>(colors[1], true, out var second))
            {
                Error(at + ".colors", "expected two distinct colors");
            }
            else
            {
                output = first | second;
                CheckLine($"{{0}}: Add X mana in any combination of {ManaPip(first)} and/or {ManaPip(second)}, where X is {card}'s power. Activate only during your turn and only once each turn.");
            }
            return new(line, required, new Effect(EffectKind.PowerMana, Trigger.Continuous, 1) { PowerManaColors = output });
        }
        if (when == "noncreatureCast" && kind == "addSourceCounters")
        {
            Fields(item, at, "line", "requires", "when", "kind", "counter", "count", "damageEachOpponent");
            Text(item, "counter", at, "power");
            int count = Count(item, "count", at, 1);
            int damage = Count(item, "damageEachOpponent", at, 100);
            CheckLine($"Whenever you cast a noncreature spell, put a +1/+1 counter on {card} and it deals {damage} damage to each opponent.");
            return new(line, required, new Effect(EffectKind.SourceCounter, Trigger.NoncreatureCast, count)
            {
                DamageEachOpponent = damage,
            })
            {
                WordingPrefix = line,
            };
        }
        if (when == "yourSecondSpell" && kind == "playExiledTop")
        {
            Fields(item, at, "line", "requires", "when", "kind", "count", "until");
            Text(item, "until", at, "endOfYourNextTurn");
            int amount = Count(item, "count", at, 1);
            CheckLine("Whenever you cast your second spell each turn, exile the top card of your library. Until the end of your next turn, you may play that card.");
            return new(line, required, new Effect(EffectKind.PlayExiledTop, Trigger.OwnSecondSpell, amount)
            {
                ThroughNextOwnTurn = true,
            });
        }
        if (when != "activation" || kind != "copyControlledSpell")
        {
            Error(at + ".when", "unsupported spell ability timing");
        }
        Fields(item, at, "line", "requires", "when", "kind", "tap", "minimumCasts", "pick");
        Text(item, "pick", at, "lastInstantOrSorcery");
        if (Flag(item, "tap", at) != true)
        {
            Error(at + ".tap", "expected a tap cost");
        }
        string[] numbers = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
        int threshold = Count(item, "minimumCasts", at, numbers.Length - 1);
        if (threshold > 0 && threshold < numbers.Length)
        {
            CheckLine($"{{T}}: Copy target instant or sorcery spell you control. You may choose new targets for the copy. Activate only if you've cast {numbers[threshold]} or more spells this turn.");
        }
        return new(line, required, new Effect(EffectKind.CopyControlledSpell, Trigger.Activation, threshold));
    }
}
