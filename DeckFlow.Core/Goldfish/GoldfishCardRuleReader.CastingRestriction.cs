using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCastingRestrictions;
using CardType = DeckFlow.Core.Goldfish.GoldfishCard.CardType;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishCastingRestrictions.Rule ReadCastingRestriction(JsonElement entry, bool local)
    {
        const string At = "castingRestriction";
        string line = Text(entry, "line", At);
        if (line.Length == 0 || line.Contains('\n') || line.Contains('\r') || line != line.Trim() || !line.EndsWith('.'))
        {
            Error(At + ".line", "expected a complete printed line");
        }
        line = GoldfishCastingRestrictions.Normalize(line);
        if (local ? Has(entry, "share") : Flag(entry, "share", At) != true)
        {
            Error(At + ".share", local ? "omit share for a local definition" : "expected a bundled shared restriction");
        }

        if (Text(entry, "players", At, "each", "opponents") == "each")
        {
            Fields(entry, At, "line", "share", "players", "spell", "limitPerTurn");
            var filter = TypedChoice(entry, "spell", At, Enum.GetValues<Spell>());
            return new(line, Kind.LimitPerTurn, filter, Count(entry, "limitPerTurn", At, 99));
        }

        if (Has(entry, "onlyFrom"))
        {
            Fields(entry, At, "line", "share", "players", "onlyFrom");
            Text(entry, "onlyFrom", At, "hand");
            return new(line, Kind.OpponentsFromHand);
        }

        Fields(entry, At, "line", "share", "players", "during", "activationTypes");
        Text(entry, "during", At, "yourTurn");
        CardType types = CardType.None;
        if (Has(entry, "activationTypes"))
        {
            foreach (var type in Items(entry, "activationTypes", At,
                (item, key) => Choice(item, key, ["artifact", "creature", "enchantment"])))
            {
                var flag = type switch
                {
                    "artifact" => CardType.Artifact,
                    "creature" => CardType.Creature,
                    "enchantment" => CardType.Enchantment,
                    _ => CardType.None,
                };
                if ((types & flag) != 0)
                {
                    Error(At + ".activationTypes", "duplicate card type");
                }
                types |= flag;
            }
        }
        return new(line, Kind.OpponentsDuringYourTurn, ActivationTypes: types);
    }
}
