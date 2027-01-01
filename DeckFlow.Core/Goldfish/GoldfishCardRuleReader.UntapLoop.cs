using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishUntapLoop;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    // This is a trusted, embedded allowlist. A local card rule must never broaden it.
    private GoldfishComboPolicy.SettledLandAbility SettledLandAbility(JsonElement item, string at)
    {
        Fields(item, at, "line", "when");
        string line = Text(item, "line", at);
        string when = Text(item, "when", at, "entry", "fromHand", "manaOnly", "millWithoutManaOrCreatures");
        bool matches = when switch
        {
            "millWithoutManaOrCreatures" => Regex.IsMatch(line, @"^\{[1-9][0-9]?\}(?:\{[WUBRGC]\})*: ")
                && line.Contains("target creature you control", StringComparison.Ordinal),
            "entry" => line.StartsWith("This land enters ", StringComparison.Ordinal)
                || line.StartsWith("When this land enters, ", StringComparison.Ordinal),
            "fromHand" => line.StartsWith("Cycling ", StringComparison.Ordinal),
            _ => line.StartsWith("{T}: Add ", StringComparison.Ordinal),
        };
        if (!matches || line.Any(char.IsControl) || line.Count(c => c == '.') != 1)
        {
            Error(at + ".line", "expected a single printed land ability with matching timing");
        }
        return new(line, when == "millWithoutManaOrCreatures");
    }

    private GoldfishUntapLoop ReadUntapLoop(JsonElement item)
    {
        const string At = "untapLoop";
        Fields(item, At, "requires", "abilities", "skipsUntap", "otherLines");
        var required = TypedChoice<CardType>(item, "requires", At, [CardType.Creature, CardType.Artifact, CardType.Land]);
        var abilities = Items(item, "abilities", At, ReadLoopAbility);
        string? skip = Has(item, "skipsUntap") ? Text(item, "skipsUntap", At, "This creature doesn't untap during your untap step.") : null;
        string[] other = Has(item, "otherLines")
            ? Items(item, "otherLines", At, (line, path) => Choice(line, path, [])) : [];
        if (abilities.Select(a => a.Action).Distinct().Count() != abilities.Length
            || abilities.Any(a => a.Action switch
            {
                Operation.UntapLands or Operation.Damage => required != CardType.Creature,
                Operation.UntapCreature or Operation.UntapSelf => required != CardType.Artifact,
                _ => required != CardType.Land,
            }) || (skip is not null && required != CardType.Creature) || other.Any(line => line.Any(char.IsControl)))
        {
            Error(At, "expected distinct abilities and a compatible source type");
        }
        return new(required, abilities, other, skip);
    }

    private Ability ReadLoopAbility(JsonElement item, string at)
    {
        string cost = Text(item, "cost", at);
        Match mana = Regex.Match(cost, @"\A(?:\{(?<amount>[1-9][0-9]?)\}(?:, (?=\{T\}))?)?(?<tap>\{T\})?\z");
        int amount = mana.Groups["amount"].Success ? int.Parse(mana.Groups["amount"].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        bool tap = mana.Groups["tap"].Success;
        string line = Text(item, "line", at);
        string kind = Text(item, "action", at, "untap", "damage", "addMana");
        string target = kind == "addMana" ? "" : Text(item, "target", at, "land", "self", "creature", "any");
        var (operation, count, body) = Parse();
        string expectedCost = amount == 0 ? "{T}" : $"{{{amount}}}" + (tap ? ", {T}" : "");
        if (!mana.Success || cost != expectedCost || tap == (operation == Operation.UntapSelf)
            || (operation == Operation.ManaPerCreature && amount != 0)
            || line != $"{cost}: {body}")
        {
            Error(at, "expected matching printed activation, cost, and effect");
        }
        return new(line, operation, amount, count);

        (Operation, int, string) Parse()
        {
            switch (kind, target)
            {
                case ("untap", "land"):
                    Fields(item, at, "line", "action", "target", "cost", "count");
                    int lands = Count(item, "count", at, 3);
                    return (Operation.UntapLands, lands, lands switch
                    {
                        1 => "Untap target land.",
                        2 => "Untap two target lands.",
                        _ => "Untap three target lands.",
                    });
                case ("untap", "self"):
                case ("untap", "creature"):
                    Fields(item, at, "line", "action", "target", "cost");
                    return target == "self"
                        ? (Operation.UntapSelf, 1, "Untap this artifact.")
                        : (Operation.UntapCreature, 1, "Untap target creature.");
                case ("damage", "any"):
                    Fields(item, at, "line", "action", "target", "cost", "amount");
                    int damage = Count(item, "amount", at, 100);
                    return (Operation.Damage, damage, $"This creature deals {damage} damage to any target.");
                case ("addMana", ""):
                    Fields(item, at, "line", "action", "color", "per", "cost");
                    Text(item, "per", at, "creature");
                    string pip = Text(item, "color", at, "white", "blue", "black", "red", "green", "colorless") switch
                    {
                        "white" => "W",
                        "blue" => "U",
                        "black" => "B",
                        "red" => "R",
                        "green" => "G",
                        _ => "C",
                    };
                    return (Operation.ManaPerCreature, 1, $"Add {{{pip}}} for each creature you control.");
                default:
                    Error(at, "unsupported action and target combination");
                    throw new InvalidOperationException();
            }
        }
    }
}
