using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishTargetProfile;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishTargetProfile ReadTargetedSpell(JsonElement item, bool local)
    {
        const string At = "targetedSpell";
        if (local ? Has(item, "share") : Flag(item, "share", At) != true)
        {
            Error(At + ".share", local ? "omit share in a local rule" : "expected a shared template");
        }
        string text = GoldfishTargetProfile.Normalize(Text(item, "text", At));
        var type = TypedChoice<CardType>(item, "type", At, [CardType.Instant, CardType.Sorcery]);
        var action = TypedChoice(item, "action", At, Enum.GetValues<Operation>());
        var target = TypedChoice(item, "target", At, Enum.GetValues<Subject>());
        int count = Count(item, "count", At, 2);
        if (action is Operation.Destroy or Operation.Exile or Operation.Shuffle
            || target is Subject.Permanent or Subject.NonlandPermanent or Subject.Artifact)
        {
            return ReadRemoval(item, text, type, action, target, count);
        }
        Fields(item, At, "text", "share", "type", "action", "target", "count", "upTo", "draw", "responseColor", "powerCounters");
        bool upTo = Flag(item, "upTo", At) == true;
        int draw = Has(item, "draw") ? Count(item, "draw", At, 10) : 0;
        var color = Has(item, "responseColor") ? TypedChoice<ManaColor>(item, "responseColor", At,
            [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green]) : ManaColor.None;
        int counters = Has(item, "powerCounters") ? Count(item, "powerCounters", At, 1) : 0;
        if ((action == Operation.PhaseOut) != (counters == 1)
            || (action == Operation.PhaseOut && (target != Subject.Creature || type != CardType.Instant)))
        {
            Error(At, "expected a printed creature counter and phase out instruction");
        }
        if (action == Operation.Blink && target != Subject.YourCreature
            || (action == Operation.ReturnNonlands) != (target == Subject.Player)
            || (count > 1 || upTo || draw > 0) && action != Operation.Bounce
            || color != ManaColor.None && (type != CardType.Instant || count != 1 || upTo || draw != 0 || target == Subject.Player))
        {
            Error(At, "incompatible targeting, action or response fields");
        }
        return new(text, type, action, target, count, upTo, draw, color) { PowerCounters = counters };
    }

    private GoldfishTargetProfile ReadRemoval(JsonElement item, string text, CardType type, Operation action, Subject target, int count)
    {
        const string At = "targetedSpell";
        string[] common = ["text", "share", "type", "action", "target", "count"];
        string? mode = null;
        string? overload = null;
        bool gainPower = false;
        bool revealTopPermanent = false;
        int? proliferate = null;
        TableControllerToken? token = null;
        // The shared template supplies exact wording. Check mechanical parameters here, and
        // compare every local declaration with its full bundled template when loading.
        switch (action, target)
        {
            case (Operation.Exile, Subject.Creature):
                Fields(item, At, [.. common, "controllerGains"]);
                gainPower = Text(item, "controllerGains", At, "power") == "power";
                break;
            case (Operation.Bounce, Subject.NonlandPermanent) when Has(item, "overload"):
                Fields(item, At, [.. common, "overload", "opponentsOnly"]);
                overload = Text(item, "overload", At);
                if (Flag(item, "opponentsOnly", At) != true || overload.Length == 0
                    || !System.Text.RegularExpressions.Regex.IsMatch(overload, @"\A(?:\{[1-9][0-9]?\})?(?:\{[WUBRGC]\}){0,10}\z")
                    || !text.EndsWith($"\nOverload {overload}", StringComparison.Ordinal))
                {
                    Error(At, "expected only opposing nonlands and the printed overload cost");
                }
                break;
            case (Operation.Destroy, Subject.Artifact):
                Fields(item, At, [.. common, "mode"]);
                mode = Text(item, "mode", At, $"• {action} target {target.ToString().ToLowerInvariant()}.");
                if (!text.Split('\n').Contains(mode, StringComparer.Ordinal))
                {
                    Error(At, "expected the complete printed mode");
                }
                break;
            case (Operation.Bounce, Subject.NonlandPermanent):
                Fields(item, At, [.. common, "proliferateAtMost"]);
                proliferate = Count(item, "proliferateAtMost", At, 100);
                break;
            case (Operation.Destroy, Subject.Creature):
                Fields(item, At, [.. common, "controllerToken"]);
                token = ReadControllerToken(Get(item, "controllerToken"), At + ".controllerToken");
                break;
            case (Operation.Shuffle, Subject.Permanent):
                Fields(item, At, [.. common, "revealTopPermanent"]);
                revealTopPermanent = Flag(item, "revealTopPermanent", At) == true;
                if (!revealTopPermanent)
                {
                    Error(At + ".revealTopPermanent", "expected true");
                }
                break;
            default:
                Error(At, "unsupported removal action and target");
                break;
        }
        if (type != CardType.Instant || count != 1)
        {
            Error(At, "expected an instant with one target");
        }
        return new(text, type, action, target, count, false, 0, ManaColor.None,
            new RemovalRiders(gainPower, proliferate, token, revealTopPermanent))
        {
            Mode = mode,
            Overload = overload,
        };
    }
}
