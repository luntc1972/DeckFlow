using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility LifePayoff(JsonElement item, string at, string card, string line, CardType required,
        string when, string kind)
    {
        string[] common = ["line", "requires", "when", "kind"];
        if (kind is "targetLosesLifeGained" or "returnAsEnchantment")
        {
            Fields(item, at, common);
            if (required != (CardType.Enchantment | CardType.Creature))
            {
                Error(at + ".requires", "expected an enchantment creature");
            }
            if (kind == "targetLosesLifeGained" && when == "lifeGained"
                && line == "Whenever you gain life, target opponent loses that much life.")
            {
                return new(line, required, new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.LifeGained, 0)
                {
                    AmountFromLifeEvent = true,
                });
            }
            const string Tail = " dies, if it was a creature, return it to the battlefield under its owner's control. It's an enchantment.";
            if (kind != "returnAsEnchantment" || when != "diesAsCreature"
                || (line != $"When {card}{Tail}" && line != $"When {GoldfishOracle.ShortName(card)}{Tail}" && line != "When this creature" + Tail))
            {
                Error(at + ".line", "expected the printed life drain or conditional return as an enchantment");
            }
            return new(line, required, new Effect(EffectKind.ReturnAsEnchantment, Trigger.DiesAsCreature, 1));
        }

        int count = Count(item, "count", at, 100);
        if (when == "activation" && kind == "gainLife")
        {
            Fields(item, at, [.. common, "count", "sacrifice", "lifeAtMost"]);
            int threshold = Count(item, "lifeAtMost", at, 100);
            if (required != CardType.Artifact || Text(item, "sacrifice", at) != "land"
                || line != $"Sacrifice a land: You gain {count} life.")
            {
                Error(at + ".line", "expected a land sacrifice for the printed life gain");
            }
            return new(line, required, new Effect(EffectKind.LifeGain, Trigger.Activation, count)
            {
                ActivationCost = new Cost(),
                PrintedActivation = new(0, false, null, null, SacrificeLandAtLife: threshold),
            });
        }
        if (required != CardType.Creature)
        {
            Error(at + ".requires", "expected a creature source");
        }
        if (when == "creatureOrArtifactEnters" && kind == "gainLife")
        {
            Fields(item, at, [.. common, "count"]);
            string subject = GoldfishOracle.ShortName(card);
            const string Condition = " or another creature or artifact you control enters, you gain ";
            string end = $"{Condition}{count} life.";
            if (line != $"Whenever {subject}{end}" && line != $"Whenever {card}{end}" && line != "Whenever this creature" + end)
            {
                Error(at + ".line", "expected a creature or artifact entry including this source");
            }
            return new(line, required, new Effect(EffectKind.LifeGain, Trigger.CreatureOrArtifactEnters, count))
            {
                WordingPrefix = line[..^end.Length] + Condition,
            };
        }
        if (when == "endStep" && kind == "draw")
        {
            Fields(item, at, [.. common, "count", "minimumLifeGained"]);
            int minimum = Count(item, "minimumLifeGained", at, 100);
            const string Prefix = "At the beginning of your end step, draw a card if you've gained ";
            if (count != 1 || line != $"{Prefix}{minimum} or more life this turn.")
            {
                Error(at + ".line", "expected one end step draw with the printed life threshold");
            }
            return new(line, required, new Effect(EffectKind.Draw, Trigger.EndStep, count) { MinimumLifeGained = minimum })
            {
                WordingPrefix = Prefix,
            };
        }

        Fields(item, at, [.. common, "count", "lifeLoss"]);
        int loss = Count(item, "lifeLoss", at, 100);
        if (when != "playerSecondSpell" || kind != "loseLifeAndCreateTreasure" || count != 1
            || line != $"Whenever a player casts their second spell each turn, you lose {loss} life and create a Treasure token.")
        {
            Error(at + ".line", "expected life loss and one Treasure for a player's second spell");
        }
        return new(line, required, new Effect(EffectKind.LoseLifeAndCreateTreasure, Trigger.PlayerSecondSpell, count)
        {
            TriggerLifeLoss = loss,
        })
        {
            AllowQuotedReminder = true,
        };
    }
}
