using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishRuleAction AttackEntry(JsonElement item, string at, GoldfishRuleEvent when, string line, string card)
    {
        string subtype = Text(item, "subtype", at);
        if (!subtype.All(c => char.IsLetter(c) || c == '-'))
        {
            Error($"{at}.subtype", "expected a single creature subtype");
        }

        Text(item, "to", at, "tappedAndAttacking");
        if (when == GoldfishRuleEvent.NonSubtypeAttacks)
        {
            Fields(item, at, "action", "count", "subtype", "pick", "take", "to", "grant", "rest");
            Text(item, "action", at, "lookAtTop");
            Text(item, "pick", at, "highestPower");
            Text(item, "rest", at, "bottomRandom");
            Text(item, "grant", at, "indestructibleThisTurn");
            Count(item, "take", at, 1);
            string[] words = ["", "", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
            int count = Count(item, "count", at, words.Length - 1);
            string top = count == 1 ? "card" : $"{words[count]} cards";
            string article = subtype.Length > 0 && "AEIOUaeiou".Contains(subtype[0]) ? "an" : "a";
            string expected = $"Whenever a non-{subtype} creature you control attacks, look at the top {top} of your library. "
                + $"You may put {article} {subtype} creature card from among them onto the battlefield tapped and attacking. "
                + "It gains indestructible until end of turn. Put the rest of the cards on the bottom of your library in a random order.";
            if (line != expected)
            {
                Error(at, "expected a matching non-subtype attack trigger and look instruction");
            }
            return new(GoldfishOperation.LookAtTop, Count: count) { AttackSubtype = subtype };
        }

        Fields(item, at, "action", "power", "toughness", "artifactSubtype", "subtype", "color", "keyword", "to", "exile");
        Text(item, "action", at, "createToken");
        Text(item, "color", at, "colorless");
        Text(item, "keyword", at, "flying");
        Text(item, "exile", at, "endOfCombat");
        string artifact = Text(item, "artifactSubtype", at, "Spacecraft");
        int power = Count(item, "power", at, 100);
        int toughness = Count(item, "toughness", at, 100);
        string name = $"{artifact} {subtype}";
        string instruction = $"attacks, create a tapped and attacking {power}/{toughness} colorless {name} artifact creature token "
            + "with flying. Exile that token at end of combat.";
        string ability = line.Split(" — ", 2)[^1];
        string[] self = [card, card.Split(',')[0], "this creature", "this Spacecraft"];
        if (!self.Any(source => ability == $"Whenever {source} {instruction}"))
        {
            Error(at, "expected an attacking token matching the printed self-attack trigger");
        }
        return new(GoldfishOperation.CreateToken, Count: 1)
        {
            AttackingToken = new GoldfishCard
            {
                Name = name,
                IsCreature = true,
                IsPermanent = true,
                Types = CardType.Creature | CardType.Artifact | CardType.Spacecraft,
                CreatureSubtypes = [subtype],
                Power = power,
                Toughness = toughness,
                HasFlying = true,
            },
        };
    }
}
