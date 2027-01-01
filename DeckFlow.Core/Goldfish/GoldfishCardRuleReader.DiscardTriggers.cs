using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility DiscardAbility(JsonElement item, string at, string card, string line, CardType required,
        string when, string kind)
    {
        string[] common = ["line", "requires", "when", "kind", "count"];
        int count = Count(item, "count", at, 100);
        if (when == "ownCardDiscarded" && kind == "damageAnyTarget")
        {
            Fields(item, at, [.. common, "gain"]);
            int gain = Count(item, "gain", at, 100);
            if (required != CardType.Enchantment
                || line != $"Whenever you discard a card, this enchantment deals {count} damage to any target and you gain {gain} life.")
            {
                Error(at + ".line", "expected one targeted damage and life gain trigger on an enchantment");
            }
            return new(line, required, new Effect(EffectKind.DamageAnyTarget, Trigger.OwnCardDiscarded, count)
            {
                DrainLifeGain = gain,
            });
        }

        if ((required & CardType.Creature) == 0)
        {
            Error(at + ".requires", "expected a creature source for this discard ability");
        }
        if (when == "anyCardDiscarded" && kind == "gainLife")
        {
            Fields(item, at, [.. common, "optional"]);
            if (Flag(item, "optional", at) != true || line != $"Whenever a player discards a card, you may gain {count} life.")
            {
                Error(at + ".line", "expected a matching optional life gain for each card discarded");
            }
            return new(line, required, new Effect(EffectKind.LifeGain, Trigger.AnyCardDiscarded, count));
        }

        Fields(item, at, common);
        if (when == "enters" && kind == "opponentsDiscard")
        {
            string[] words = ["", "a card", "two cards", "three cards", "four cards", "five cards", "six cards",
                "seven cards", "eight cards", "nine cards", "ten cards"];
            if (count >= words.Length || !Matches("When ", $" enters, each opponent discards {words[count]}."))
            {
                Error(at + ".line", "expected this creature's entry trigger discarding one to ten cards per opponent");
            }
            return new(line, required, new Effect(EffectKind.OpponentsDiscard, Trigger.Resolution, count));
        }
        if (when != "discardBatch" || kind != "damageOpponents" || !Matches(
            "Whenever a player discards one or more cards, ", $" deals {count} damage to each opponent."))
        {
            Error(at + ".line", "expected a matching damage trigger for each player discarding one or more cards");
        }
        return new(line, required, new Effect(EffectKind.OpponentLifeLoss, Trigger.DiscardBatch, count));

        bool Matches(string prefix, string suffix) => line == prefix + card + suffix
            || line == prefix + GoldfishOracle.ShortName(card) + suffix || line == prefix + "this creature" + suffix;
    }
}
