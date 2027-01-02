using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    // The original local back-face syntax used "attacks" and "effect".
    private GoldfishPrintedAbility LegacyAttack(JsonElement item, string at, string card)
    {
        Fields(item, at, "line", "when", "effect", "amount", "colors", "abilityWord");
        Text(item, "when", at, "attacks");
        string kind = Text(item, "effect", at, "damageEachOpponent");
        return ReadAttack(item, at, card, CardType.Creature, kind);
    }

    private GoldfishPrintedAbility ReadAttack(JsonElement item, string at, string card, CardType required, string kind)
    {
        if ((required & CardType.Creature) == 0)
        {
            Error(at + ".requires", "expected an attacking creature");
        }
        string prefix = $"Whenever {card} attacks, ";
        if (Has(item, "abilityWord"))
        {
            string label = Text(item, "abilityWord", at);
            if (label.Length > 32 || !label.All(char.IsLetter))
            {
                Error(at + ".abilityWord", "expected a single ability word");
            }
            prefix = label + " — " + prefix;
        }

        Effect effect;
        string action;
        if (kind == "draw")
        {
            string[] words = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
            int count = Count(item, "count", at, 10);
            action = count == 1 ? "draw a card." : $"draw {words[count]} cards.";
            effect = new Effect(EffectKind.Draw, Trigger.SelfAttack, count);
        }
        else
        {
            Text(item, "amount", at, "noncreatureNonlandCardsInGraveyard");
            action = "it deals X damage to each opponent, where X is the number of noncreature, nonland cards in your graveyard.";
            effect = new Effect(EffectKind.DamageByGraveyard, Trigger.SelfAttack, 1);
        }
        string line = Text(item, "line", at, prefix + action);
        return new(line, required, effect) { WordingPrefix = line };
    }
}
