using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private TableCounterspell.Rule ReadCounterspell(JsonElement item)
    {
        const string At = "counterspell";
        string action = Text(item, "action", At, "counter", "counterOthers", "returnToHand");
        string line = Text(item, "line", At);
        string expected;
        bool uncounterable = false;
        ManaColor sacrifice = ManaColor.None;
        TableControllerToken? token = null;
        TableCounterspell.DeclinedGift? gift = null;
        int? proliferate = null;
        if (action == "counterOthers")
        {
            Fields(item, At, "action", "line");
            expected = "Choose one —\n• Counter all other spells.";
        }
        else if (action == "returnToHand")
        {
            Fields(item, At, "action", "line", "target", "gift");
            Text(item, "target", At, "any");
            if (Has(item, "gift"))
            {
                const string GiftAt = At + ".gift";
                var details = Get(item, "gift");
                Fields(details, GiftAt, "policy", "line", "reminder", "rider");
                Text(details, "policy", GiftAt, "decline");
                gift = new(Text(details, "line", GiftAt), Text(details, "reminder", GiftAt), Text(details, "rider", GiftAt));
            }
            expected = "Return target spell to its owner's hand.";
        }
        else
        {
            Fields(item, At, "action", "line", "target", "uncounterable", "sacrificeNontokenCreature", "controllerToken", "proliferateAtMost");
            string target = Text(item, "target", At, "any", "noncreature", "enchantmentInstantSorcery") switch
            {
                "noncreature" => "noncreature ",
                "enchantmentInstantSorcery" => "enchantment, instant, or sorcery ",
                _ => "",
            };
            expected = $"Counter target {target}spell.";
            if (Has(item, "uncounterable"))
            {
                uncounterable = Flag(item, "uncounterable", At) == true;
                if (!uncounterable)
                {
                    Error(At + ".uncounterable", "omit the flag or set it to true");
                }
                expected = "This spell can't be countered.\n" + expected;
            }
            if (Has(item, "sacrificeNontokenCreature"))
            {
                sacrifice = TypedChoice<ManaColor>(item, "sacrificeNontokenCreature", At,
                    [ManaColor.Blue, ManaColor.Green, ManaColor.Black, ManaColor.Red, ManaColor.White]);
                expected = $"You may sacrifice a nontoken {RuleName(sacrifice)} creature rather than pay this spell's mana cost.\n" + expected;
            }
            if (Has(item, "controllerToken"))
            {
                token = ReadControllerToken(Get(item, "controllerToken"), At + ".controllerToken");
                expected += $" Its controller creates a {token.Description}.";
            }
            if (Has(item, "proliferateAtMost"))
            {
                proliferate = Count(item, "proliferateAtMost", At, 100);
                expected += $" If that spell's mana value was {proliferate} or less, proliferate.";
            }
        }
        if (line != expected)
        {
            Error(At + ".line", "expected the exact supported printed instructions for these options");
        }
        return new(line, uncounterable, sacrifice, token, proliferate, action == "counterOthers", action == "returnToHand", gift);
    }

    private TableControllerToken ReadControllerToken(JsonElement item, string at)
    {
        Fields(item, at, "power", "toughness", "color", "subtypes", "flying");
        int power = Count(item, "power", at, 100);
        int toughness = Count(item, "toughness", at, 100);
        var color = TypedChoice<ManaColor>(item, "color", at,
            [ManaColor.Blue, ManaColor.Green, ManaColor.Black, ManaColor.Red, ManaColor.White]);
        string subtypes = Text(item, "subtypes", at);
        if (subtypes.Split(' ').Any(word => word.Length == 0 || !char.IsAsciiLetterUpper(word[0]) || !word.All(char.IsAsciiLetter)))
        {
            Error(at + ".subtypes", "expected space-separated creature types");
        }
        if (!Has(item, "flying"))
        {
            Error(at + ".flying", "expected true or false");
        }
        return new(power, toughness, color, subtypes, Flag(item, "flying", at) == true);
    }
}
