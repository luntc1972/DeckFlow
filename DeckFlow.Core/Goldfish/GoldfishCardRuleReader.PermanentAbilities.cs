using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility PermanentAbility(JsonElement item, string at, string card, string line,
        CardType required, string when, string kind)
    {
        string[] common = ["line", "requires", "when", "kind"];
        string name = GoldfishOracle.ShortName(card);
        void Expect(string text)
        {
            if (line != text)
            {
                Error(at + ".line", "expected the exact printed condition and effect");
            }
        }

        if (required != CardType.Creature && required != (CardType.Artifact | CardType.Creature))
        {
            Error(at + ".requires", "expected a creature or artifact creature");
        }
        switch (when, kind)
        {
            case ("selfOrOtherNontokenLegendaryEnters", "food"):
                Fields(item, at, [.. common, "count"]);
                _ = Count(item, "count", at, 1);
                Expect($"Whenever {name} or another nontoken legendary permanent you control enters, create a Food token.");
                return new(line, required, new Effect(EffectKind.Food, Trigger.SelfOrOtherNontokenLegendaryEnters, 1))
                {
                    AllowQuotedReminder = true,
                };
            case ("historicCast", "graveyardToBattlefield"):
                Fields(item, at, [.. common, "target", "maximumManaValue", "policy"]);
                Text(item, "target", at, "creature");
                Text(item, "policy", at, "comboThenHighestValue");
                int maximum = Count(item, "maximumManaValue", at, 100);
                Expect($"Whenever you cast a historic spell, return target creature card with mana value {maximum} or less from your graveyard to the battlefield.");
                return new(line, required, new Effect(EffectKind.GraveyardToBattlefield, Trigger.HistoricCast, 1)
                {
                    MaximumTargetManaValue = maximum,
                    RecoveryTarget = RecoveryFilter.Creature,
                });
            case ("firstMain", "draw"):
                Fields(item, at, [.. common, "count", "discard", "unlessDifferentLandNames"]);
                _ = Count(item, "count", at, 1);
                _ = Count(item, "discard", at, 1);
                string[] words = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
                int minimum = Count(item, "unlessDifferentLandNames", at, words.Length - 1);
                Expect($"At the beginning of your first main phase, draw a card. Then discard a card unless you control {words[minimum]} or more differently named lands.");
                return new(line, required, new Effect(EffectKind.Draw, Trigger.FirstMain, 1)
                {
                    DiscardUnlessDifferentLandNames = minimum,
                });
            case ("firstMain", "addCounters"):
                Fields(item, at, [.. common, "count", "counter", "to", "then"]);
                _ = Count(item, "count", at, 1);
                Text(item, "counter", at, "+1/+1");
                Text(item, "to", at, "self");
                var next = Get(item, "then");
                Fields(next, at + ".then", "kind", "color", "amount");
                Text(next, "kind", at + ".then", "mana");
                Text(next, "amount", at + ".then", "counterCount");
                var color = TypedChoice<ManaColor>(next, "color", at + ".then",
                    [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green, ManaColor.Colorless]);
                string symbol = color switch
                {
                    ManaColor.White => "{W}",
                    ManaColor.Blue => "{U}",
                    ManaColor.Black => "{B}",
                    ManaColor.Red => "{R}",
                    ManaColor.Green => "{G}",
                    _ => "{C}",
                };
                string start = $"At the beginning of your first main phase, put a +1/+1 counter on {name}, then add an amount of {symbol} equal to the number of counters on ";
                if (!line.StartsWith(start, StringComparison.Ordinal) || line[start.Length..] is not ("it." or "her." or "him." or "them."))
                {
                    Error(at + ".line", "expected the printed counter and mana color");
                }
                return new(line, required, new Effect(EffectKind.SourceCounter, Trigger.FirstMain, 1) { CounterManaColor = color });
            case ("continuous", "grantFlying"):
                Fields(item, at, [.. common, "to"]);
                Text(item, "to", at, "otherArtifactCreatures");
                Expect("Other artifact creatures you control have flying.");
                return new(line, required, new Effect(EffectKind.GrantArtifactFlying, Trigger.Continuous, 0));
            case ("selfEnters", "animate"):
                Fields(item, at, [.. common, "objects", "power", "toughness", "until"]);
                Text(item, "objects", at, "noncreatureArtifacts");
                Text(item, "until", at, "endOfTurn");
                int power = Count(item, "power", at, 100);
                if (Count(item, "toughness", at, 100) != power)
                {
                    Error(at + ".toughness", "only equal base power and toughness are supported");
                }
                Expect($"When this creature enters, each noncreature artifact you control becomes a {power}/{power} artifact creature until end of turn.");
                return new(line, required, new Effect(EffectKind.AnimateArtifacts, Trigger.Resolution, power));
            default:
                Error(at, "unknown permanent trigger or effect");
                throw new InvalidOperationException();
        }
    }
}
