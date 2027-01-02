using System.Text.Json;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishSpellResponse ReadSpellResponse(JsonElement item)
    {
        const string At = "spellResponse";
        var effect = TypedChoice<SpellResponseEffect>(item, "effect", At,
            [SpellResponseEffect.ProtectPlayerAndPermanents, SpellResponseEffect.OpponentsCannotCast, SpellResponseEffect.TargetPlayerDiscards]);
        switch (effect)
        {
            case SpellResponseEffect.ProtectPlayerAndPermanents:
                Fields(item, At, "effect", "line", "gift", "promise", "duration");
                Text(item, "gift", At, "card");
                Text(item, "duration", At, "untilEndOfTurn");
                bool promise = Text(item, "promise", At, "firstOpponent", "decline") == "firstOpponent";
                return new(effect, Text(item, "line", At,
                    "You and permanents you control gain hexproof until end of turn. If the gift was promised, permanents you control also gain indestructible until end of turn."),
                    Promise: promise);
            case SpellResponseEffect.OpponentsCannotCast:
                Fields(item, At, "effect", "line", "duration");
                Text(item, "duration", At, "thisTurn");
                return new(effect, Text(item, "line", At, "Your opponents can't cast spells this turn."));
            default:
                Fields(item, At, "effect", "line", "target", "count", "copy", "preferSelfForDescend");
                Text(item, "target", At, "largestHand");
                Text(item, "copy", At, "decline");
                bool preferSelf = Flag(item, "preferSelfForDescend", At) ?? false;
                string[] words = ["", "a", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
                int count = Count(item, "count", At, 10);
                string cards = count == 1 ? "a card" : words[count] + " cards";
                return new(effect, Text(item, "line", At,
                    $"Target player discards {cards}. That player may copy this spell and may choose a new target for that copy."),
                    count, PreferSelfForDescend: preferSelf);
        }
    }
}
