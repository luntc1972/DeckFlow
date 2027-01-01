using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishTargetProfile;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishTargetProfile ReadTargetedSpell(JsonElement item, bool local)
    {
        const string At = "targetedSpell";
        Fields(item, At, "text", "share", "type", "action", "target", "count", "upTo", "draw", "responseColor");
        if (local ? Has(item, "share") : Flag(item, "share", At) != true)
        {
            Error(At + ".share", local ? "omit share in a local rule" : "expected a shared template");
        }
        string text = GoldfishTargetProfile.Normalize(Text(item, "text", At));
        var type = TypedChoice<CardType>(item, "type", At, [CardType.Instant, CardType.Sorcery]);
        var action = TypedChoice(item, "action", At, Enum.GetValues<Operation>());
        var target = TypedChoice(item, "target", At, Enum.GetValues<Subject>());
        int count = Count(item, "count", At, 2);
        bool upTo = Flag(item, "upTo", At) == true;
        int draw = Has(item, "draw") ? Count(item, "draw", At, 10) : 0;
        var color = Has(item, "responseColor") ? TypedChoice<ManaColor>(item, "responseColor", At,
            [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green]) : ManaColor.None;
        if (action == Operation.Blink && target != Subject.YourCreature
            || (action == Operation.ReturnNonlands) != (target == Subject.Player)
            || (count > 1 || upTo || draw > 0) && action != Operation.Bounce
            || color != ManaColor.None && (type != CardType.Instant || count != 1 || upTo || draw != 0 || target == Subject.Player))
        {
            Error(At, "incompatible targeting, action or response fields");
        }
        return new(text, type, action, target, count, upTo, draw, color);
    }
}
