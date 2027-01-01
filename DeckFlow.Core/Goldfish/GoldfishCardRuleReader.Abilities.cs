using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility PrintedAbility(JsonElement item, string at)
    {
        string line = Text(item, "line", at);
        if (line.Contains('\n') || line.Contains('\r') || line != line.Trim() || GoldfishCardProfiler.RuleLine(line).Length == 0)
        {
            Error(at + ".line", "expected one nonempty, trimmed Oracle line");
        }

        CardType required = Text(item, "requires", at, "artifact", "creature", "artifactCreature") switch
        {
            "artifact" => CardType.Artifact,
            "creature" => CardType.Creature,
            _ => CardType.Artifact | CardType.Creature,
        };
        string when = Text(item, "when", at);
        string kind = Text(item, "kind", at);
        if (kind is "evolve" or "noncreatureTokenPump" && (required & CardType.Creature) == 0)
        {
            Error(at + ".requires", "expected a creature source");
        }
        string[] allowed = ["line", "requires", "when", "kind"];
        Fields(item, at, (when, kind) switch
        {
            ("turnStart", "echo") or ("activation", "doubleCreatureCounters") => [.. allowed, "cost"],
            ("activation", "draw") => [.. allowed, "sacrificeFood", "count"],
            ("activation", "targetCreatureCounter") => [.. allowed, "sacrifice", "count"],
            ("activation", "food") => [.. allowed, "cost", "tap", "count"],
            ("tokenSacrificed", "treasure") => [.. allowed, "tokens", "tapped", "count"],
            ("tokenSacrificed", _) => [.. allowed, "tokens", "count"],
            (_, "targetCreatureCounter" or "otherCreatureCounter" or "evolve" or "noncreatureTokenPump" or "chooseClueFoodTreasure" or "food") => [.. allowed, "count"],
            _ => allowed,
        });

        if (when == "tokenSacrificed")
        {
            return TokenSacrifice(item, at, line, required, kind);
        }

        Effect effect = (when, kind) switch
        {
            ("otherPermanentEnters", "millOpponents") => new(EffectKind.MillOpponents, Trigger.OtherPermanentEnters, 1),
            ("landfall", "targetCreatureCounter") => new(EffectKind.TargetCreatureCounter, Trigger.Landfall, Amount()),
            ("activation", "doubleCreatureCounters") => new(EffectKind.DoubleCreatureCounters, Trigger.Activation, 0)
            {
                ActivationCost = PrintedCost(item, at, line, echo: false),
            },
            ("otherCreatureEnters", "evolve") => new(EffectKind.Evolve, Trigger.OtherCreatureEnters, Amount()),
            ("selfCountersAdded", "investigate") => new(EffectKind.InvestigateFromCounters, Trigger.SelfCountersAdded, 0),
            ("continuous", "tokenGreenMana") => new(EffectKind.TokenGreenMana, Trigger.Continuous, 1),
            ("turnStart", "echo") => new(EffectKind.Echo, Trigger.TurnStart, PrintedCost(item, at, line, echo: true).Generic),
            ("activation", "targetCreatureCounter") => SacrificeArtifact(),
            ("continuous", "addFoodToTokenCreation") => new(EffectKind.ReplaceTokenWithAdditionalFood, Trigger.Continuous, 1),
            ("activation", "draw") => new(EffectKind.SacrificeFoodForDraw, Trigger.Activation, Amount())
            {
                ActivationCost = new Cost(),
                ActivationFoodCost = Count(item, "sacrificeFood", at, 100),
            },
            ("continuous", "noncreatureTokenPump") => new(EffectKind.NoncreatureTokenPump, Trigger.Continuous, Amount(1)),
            ("enters", "chooseClueFoodTreasure") => new(EffectKind.ChooseClueFoodTreasure, Trigger.Resolution, Amount(1)),
            ("anyTokenMade", "otherCreatureCounter") => new(EffectKind.OtherCreatureCounter, Trigger.AnyTokenMade, Amount(1)),
            ("enters", "food") => new(EffectKind.Food, Trigger.Resolution, Amount()),
            ("activation", "food") => new(EffectKind.Food, Trigger.Activation, Amount())
            {
                ActivationCost = PrintedCost(item, at, line, echo: false, tap: true),
                ActivationTaps = RequiredTap(item, at, "tap"),
            },
            ("entersOrAttacks", "food") => new(EffectKind.Food, Trigger.EntersOrAttacks, Amount()),
            _ => UnknownAbility(at),
        };
        return new(line, required, effect);

        int Amount(int max = 100) => Count(item, "count", at, max);

        Effect SacrificeArtifact()
        {
            Text(item, "sacrifice", at, "artifact");
            return new(EffectKind.SacrificeArtifactForCounter, Trigger.Activation, Amount()) { ActivationCost = new Cost() };
        }
    }

    private GoldfishPrintedAbility TokenSacrifice(JsonElement item, string at, string line, CardType required, string kind)
    {
        string[] tokens = Items(item, "tokens", at, (value, path) => Choice(value, path, ["clue", "food"]));
        if (tokens.Distinct().Count() != tokens.Length)
        {
            Error(at + ".tokens", "expected distinct token types");
        }
        int count = Count(item, "count", at, kind == "explore" ? 1 : 100);
        if (tokens.Length == 0)
        {
            return new(line, required, UnknownAbility(at));
        }
        return new(line, required, OnSacrifice(tokens[0]), tokens.Length > 1 ? OnSacrifice(tokens[1]) : null);

        Effect OnSacrifice(string token)
        {
            var trigger = token == "clue" ? Trigger.ClueSacrificed : Trigger.TokenSacrificed;
            var effect = kind switch
            {
                "treasure" when token == "food" => new Effect(EffectKind.Treasure, trigger, count)
                {
                    TokensEnterTapped = RequiredTap(item, at, "tapped"),
                },
                "explore" => new Effect(EffectKind.Explore, trigger, count),
                "otherCreatureCounter" when token == "clue" => new Effect(EffectKind.OtherCreatureCounter, trigger, count),
                _ => UnknownAbility(at),
            };
            return token == "clue" ? effect : effect with { TokenType = GoldfishTokenType.Food };
        }
    }

    private Effect UnknownAbility(string at)
    {
        Error(at + ".kind", "unknown printed ability");
        return new(default, default, 0);
    }

    private bool RequiredTap(JsonElement item, string at, string field)
    {
        if (Flag(item, field, at) != true)
        {
            Error(at + "." + field, "expected true");
        }
        return true;
    }

    private Cost PrintedCost(JsonElement item, string at, string line, bool echo, bool tap = false)
    {
        string cost = Text(item, "cost", at);
        if (cost.Length == 0 || !Regex.IsMatch(cost, @"\A(?:\{[1-9][0-9]?\})?(?:\{[WUBRGC]\}){0,10}\z")
            || (echo ? line != $"Echo {cost}" : !line.StartsWith(cost + (tap ? ", {T}: " : ": "), StringComparison.Ordinal)))
        {
            Error(at + ".cost", "expected the printed braced mana cost");
            return new Cost();
        }

        var parsed = GoldfishCostParser.Parse(cost);
        if (!parsed.IsPayable || (echo && parsed.Symbols.Count != 0))
        {
            Error(at + ".cost", echo ? "echo requires generic mana" : "unsupported mana cost");
        }
        return parsed;
    }
}
