using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility MagecraftAbility(JsonElement item, string at, string card, string line, CardType required,
        string when, string kind)
    {
        string[] common = ["requires", "line", "when", "kind", "count"];
        if (required is not (CardType.Creature or CardType.Artifact or CardType.Enchantment))
        {
            Error(at + ".requires", "expected a permanent source");
        }
        if (kind != "pumpSource")
        {
            _ = Count(item, "count", at, kind == "vanishing" ? 100 : 1);
        }

        switch (when, kind)
        {
            case ("noncreatureCast", "prowess") when required == CardType.Creature:
                Fields(item, at, common);
                Require("Prowess");
                return new(line, required, new Effect(EffectKind.Prowess, Trigger.NoncreatureCast, 1))
                {
                    WordingPrefix = "Prowess",
                };
            case ("continuous", "additionalTrigger"):
                var extra = new Effect(EffectKind.AdditionalTrigger, Trigger.Continuous, 1);
                if (Has(item, "cause"))
                {
                    Fields(item, at, [.. common, "cause"]);
                    Text(item, "cause", at, "castOrCopyInstantOrSorcery");
                    Require("If you casting or copying an instant or sorcery spell causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time.");
                    extra = extra with { TriggeredByInstantOrSorcery = true };
                }
                else
                {
                    Fields(item, at, [.. common, "sourceType", "otherSourceType"]);
                    string source = Subtype(Get(item, "sourceType"), at + ".sourceType");
                    string other = Subtype(Get(item, "otherSourceType"), at + ".otherSourceType");
                    Require($"If a triggered ability of a {source} or another {other} you control triggers, that ability triggers an additional time.");
                    extra = extra with { TriggerSourceType = source, OtherTriggerSourceType = other };
                }
                return new(line, required, extra) { WordingPrefix = line };
            case ("castOrCopyInstantOrSorcery", "pumpSource") when required == CardType.Creature:
                Fields(item, at, "requires", "line", "when", "kind", "power", "toughness", "until");
                int amount = Count(item, "power", at, 20);
                if (Count(item, "toughness", at, 20) != amount)
                {
                    Error(at + ".toughness", "expected equal power and toughness changes");
                }
                Text(item, "until", at, "endOfTurn");
                const string Prefix = "Magecraft — Whenever you cast or copy an instant or sorcery spell, ";
                string suffix = $" gets +{amount}/+{amount} until end of turn.";
                if (line != Prefix + card + suffix && line != Prefix + GoldfishOracle.ShortName(card) + suffix)
                {
                    Require(Prefix + "this creature" + suffix);
                }
                return new(line, required, new Effect(EffectKind.Prowess, Trigger.CastOrCopyInstantOrSorcery, amount))
                {
                    WordingPrefix = Prefix,
                };
            case ("noncreatureCast", "addExistingCounter"):
                Fields(item, at, [.. common, "target", "policy"]);
                Text(item, "target", at, "permanent");
                Text(item, "policy", at, "loyaltyThenPower");
                const string Counter = "Whenever you cast a noncreature spell, choose a counter on target permanent. ";
                Require(Counter + "Put an additional counter of that kind on that permanent.");
                return new(line, required, new Effect(EffectKind.AddExistingCounter, Trigger.NoncreatureCast, 1))
                {
                    WordingPrefix = Counter,
                };
            case ("enters", "vanishing"):
                Fields(item, at, common);
                int counters = Count(item, "count", at, 100);
                Require($"Vanishing {counters}");
                return new(line, required, new Effect(EffectKind.RemoveTimeCounter, Trigger.TurnStart, counters),
                    new Effect(EffectKind.SacrificeSource, Trigger.LastTimeCounterRemoved, 1))
                {
                    WordingPrefix = "Vanishing ",
                };
            case ("playerSecondSpell", "proliferate"):
                Fields(item, at, common);
                const string Second = "Whenever a player casts their second spell each turn, ";
                Require(Second + "proliferate.");
                return new(line, required, new Effect(EffectKind.Proliferate, Trigger.PlayerSecondSpell, 1))
                {
                    WordingPrefix = Second,
                };
            default:
                return new(line, required, UnknownAbility(at));
        }

        void Require(string expected)
        {
            if (line != expected)
            {
                Error(at + ".line", "expected matching printed timing, conditions and effect");
            }
        }
    }
}
