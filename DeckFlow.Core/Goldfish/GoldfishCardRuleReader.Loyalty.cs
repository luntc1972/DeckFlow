using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Operation = DeckFlow.Core.Goldfish.GoldfishLoyaltyMode.Action;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishLoyaltyMode LoyaltyMode(JsonElement item, string at) => LoyaltyMode(item, at, null);

    private GoldfishLoyaltyMode LoyaltyMode(JsonElement item, string at, string? self)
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
        var require = Has(item, "require") ? TypedChoice<GoldfishLoyaltyMode.Requirement>(item, "require", at,
            [GoldfishLoyaltyMode.Requirement.Creature, GoldfishLoyaltyMode.Requirement.InstantOrSorceryInHand,
                GoldfishLoyaltyMode.Requirement.LibraryMatch, GoldfishLoyaltyMode.Requirement.OtherPermanentOfColor])
            : GoldfishLoyaltyMode.Requirement.None;
        if ((require == GoldfishLoyaltyMode.Requirement.OtherPermanentOfColor) != (action == Operation.DamageThenDrawIfColor))
        {
            Error(at, "the color-dependent damage mode requires another permanent of that color");
        }
        if (require == GoldfishLoyaltyMode.Requirement.LibraryMatch && action != Operation.SearchLibrary)
        {
            Error(at + ".require", "libraryMatch needs a library search");
        }
        GoldfishCardFilter? find = null;
        GoldfishCardFilter? target = null;
        GoldfishCardFilter? counterIf = null;
        int? maximum = null;
        bool team = false;
        string[] common = ["line", "cost", "action", "keepLoyalty", "maxHand", "require"];
        ManaColor[] colors = [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];
        int count = 0;
        int discard = 0;
        int power = 0;
        int toughness = 0;
        ManaColor color = ManaColor.None;
        string? subtype = null;
        GoldfishTokenType? token = null;
        switch (action)
        {
            case Operation.ReduceInstantSorceryCost:
                Fields(item, at, [.. common, "count", "until"]);
                count = Count(item, "count", at, 100);
                Text(item, "until", at, "yourNextTurn");
                CheckBody($"Until your next turn, instant and sorcery spells you cast cost {{{count}}} less to cast.");
                break;
            case Operation.DamageThenDrawIfColor:
                Fields(item, at, [.. common, "count", "pick", "color"]);
                count = Count(item, "count", at, 100);
                Text(item, "pick", at, "oneOpponent");
                color = TypedChoice(item, "color", at, colors);
                if (self is null)
                {
                    Error(at, "expected a named planeswalker face");
                }
                CheckBody($"{self} deals {count} damage divided as you choose among one or two targets. Draw a card if you control a {RuleName(color)} permanent other than {self}.");
                break;
            case Operation.SearchLibrary:
                Fields(item, at, [.. common, "find", "maximumManaValue", "to"]);
                find = Filter(Get(item, "find"), at + ".find", false);
                Text(item, "to", at, "hand");
                maximum = Count(item, "maximumManaValue", at, 100);
                string cardType = PrintedType(find);
                CheckBody($"Search your library for {WithArticle(cardType)} card with mana value {maximum} or less, "
                    + "reveal it, put it into your hand, then shuffle.");
                break;
            case Operation.Untap:
                Fields(item, at, [.. common, "target", "counterIf", "count"]);
                target = Filter(Get(item, "target"), at + ".target", true);
                counterIf = Filter(Get(item, "counterIf"), at + ".counterIf", true);
                count = Count(item, "count", at, 1);
                string targets = target.Types == CardType.None && target.Alternatives is [var a, var b] && Plain(target)
                    ? $"{PrintedType(a)} or {PrintedType(b)}" : PrintedType(target);
                CheckBody($"Untap target {targets}. If it's {WithArticle(PrintedType(counterIf))}, put a +1/+1 counter on it.");
                break;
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
            case Operation.CreateToken:
                Fields(item, at, [.. common, "token", "count"]);
                token = TypedChoice(item, "token", at, Enum.GetValues<GoldfishTokenType>());
                count = Count(item, "count", at, 10);
                CheckBody($"Create {CountedPhrase(count, token.Value + " token")}.");
                break;
            case Operation.CreateCreatureToken:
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
                string keywords = action == Operation.CreateProwessToken ? " with prowess" : "";
                CheckBody($"Create {article} {power}/{toughness} {description} {subtype} creature token{keywords}.");
                if (!Regex.IsMatch(subtype, @"\A[A-Z][a-z]{1,29}\z"))
                {
                    Error(at + ".line", "expected one supported creature subtype");
                }
                break;
            case Operation.Draw:
                Fields(item, at, [.. common, "count", "teamCounters"]);
                count = Count(item, "count", at, 10);
                team = Has(item, "teamCounters");
                if (team)
                {
                    Text(item, "teamCounters", at, "handSize");
                    // The linked effect must match a bundled printed instruction.
                    if (!line.Contains($": Draw {Cards(count)}. Then ", StringComparison.Ordinal))
                    {
                        Error(at + ".line", "expected the printed draw followed by the counter effect");
                    }
                }
                else
                {
                    CheckBody($"Draw {Cards(count)}.");
                }
                break;
            case Operation.Scry:
                Fields(item, at, [.. common, "count"]);
                count = Count(item, "count", at, 1);
                CheckBody($"Scry {count}.");
                break;
            case Operation.CopyNextInstantOrSorcery:
                Fields(item, at, common);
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

        return new(line, cost, action, count, discard, color, subtype, power, toughness, keep, maxHand, Require: require, TeamCounters: team)
        {
            Token = token,
            Find = find,
            MaximumManaValue = maximum,
            Target = target,
            CounterIf = counterIf,
        };

        static string WithArticle(string type) => type.StartsWith('a') ? "an " + type : "a " + type;

        static bool Plain(GoldfishCardFilter filter) => !filter.Basic && !filter.Legendary && filter.Subtypes.Length == 0
            && filter.Tapped is null && !filter.ExcludeSource;

        string PrintedType(GoldfishCardFilter filter)
        {
            if (Plain(filter) && filter.Alternatives.Length == 0)
            {
                if (filter.Types == (CardType.Artifact | CardType.Creature))
                {
                    return "artifact creature";
                }
                if (filter.Types is CardType.Creature or CardType.Artifact or CardType.Land)
                {
                    return RuleName(filter.Types);
                }
            }
            Error(at, "expected a supported permanent type");
            return "";
        }

        void CheckBody(string expected)
        {
            if (line[(line.IndexOf(':') + 1)..].Trim() != expected)
            {
                Error(at + ".line", "expected the exact printed action and amount");
            }
        }

        static string Cards(int number) => CountedPhrase(number, "card");
    }

    private static string CountedPhrase(int number, string noun)
    {
        string[] words = ["", "a", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
        return words[number] + " " + noun + (number == 1 ? "" : "s");
    }
}
