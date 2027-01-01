using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishLandActivation LandActivation(JsonElement entry)
    {
        const string At = "landActivation";
        var action = TypedChoice(entry, "action", At, Enum.GetValues<GoldfishLandAction>());
        Fields(entry, At, action switch
        {
            GoldfishLandAction.Animate => ["line", "cost", "tap", "action", "power", "toughness", "duration",
                "artifact", "flying", "infect", "subtypes", "allCreatureTypes"],
            GoldfishLandAction.Scry => ["line", "cost", "tap", "tapCreature", "condition", "action", "count"],
            GoldfishLandAction.CreateToken => ["line", "cost", "tap", "tapCreature", "condition", "action", "count", "token"],
            GoldfishLandAction.CantBeBlocked => ["line", "cost", "tap", "tapCreature", "condition", "action", "target", "duration"],
            GoldfishLandAction.Pump => ["line", "cost", "tap", "tapCreature", "condition", "action", "target", "power", "toughness", "duration"],
            _ => ["line", "cost", "tap", "tapCreature", "condition", "action", "target"],
        });
        bool tapSource = action != GoldfishLandAction.Animate;
        if (Flag(entry, "tap", At) != tapSource)
        {
            Error(At + ".tap", tapSource ? "expected true" : "expected false");
        }

        bool tapCreature = Flag(entry, "tapCreature", At) == true;
        bool legendary = Has(entry, "condition") && Text(entry, "condition", At, "legendaryCreature") == "legendaryCreature";
        string line = Text(entry, "line", At);
        string cost = Text(entry, "cost", At);
        string prefix = cost + (tapSource ? ", {T}" : "") + (tapCreature ? ", Tap an untapped creature you control" : "") + ": ";
        if (!Regex.IsMatch(cost, @"\A(?:\{[1-9][0-9]?\})?(?:\{[WUBRGC]\}){0,10}\z")
            || !line.StartsWith(prefix, StringComparison.Ordinal) || line.Length <= prefix.Length
            || line.Contains('\n') || line.Contains('\r') || line != line.Trim())
        {
            Error(At + ".line", "expected one printed ability with the specified mana and tap costs");
        }

        var parsed = GoldfishCostParser.Parse(cost);
        if (!parsed.IsPayable)
        {
            Error(At + ".cost", "unsupported mana cost");
        }

        if (action == GoldfishLandAction.Animate)
        {
            Text(entry, "duration", At, "untilEndOfTurn");
            bool all = Flag(entry, "allCreatureTypes", At) == true;
            string[] subtypes = Has(entry, "subtypes") ? Items(entry, "subtypes", At, Subtype) : [];
            if (all && subtypes.Length != 0)
            {
                Error(At + ".subtypes", "cannot combine subtypes with allCreatureTypes");
            }
            if (subtypes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != subtypes.Length)
            {
                Error(At + ".subtypes", "expected unique subtypes");
            }

            return new(line, parsed, action, false, false,
                Power: Count(entry, "power", At, 100), Toughness: Count(entry, "toughness", At, 100),
                Animation: new(Flag(entry, "artifact", At) == true, Flag(entry, "flying", At) == true,
                    Flag(entry, "infect", At) == true, all, Array.AsReadOnly(subtypes)));
        }

        if (action == GoldfishLandAction.GraveyardToTop)
        {
            var type = TypedChoice(entry, "target", At, new[] { CardType.Artifact, CardType.Creature, CardType.Instant, CardType.Sorcery });
            return new(line, parsed, action, tapCreature, legendary, GraveyardType: type);
        }

        if (action == GoldfishLandAction.Untap)
        {
            var target = TypedChoice<GoldfishLandTarget>(entry, "target", At,
                [GoldfishLandTarget.Creature, GoldfishLandTarget.LegendaryCreature, GoldfishLandTarget.LegendaryPermanent]);
            return new(line, parsed, action, tapCreature, legendary, Target: target);
        }

        if (action is GoldfishLandAction.CantBeBlocked or GoldfishLandAction.Pump)
        {
            Text(entry, "duration", At, "untilEndOfTurn");
            var target = TypedChoice<GoldfishLandTarget>(entry, "target", At,
                [GoldfishLandTarget.Creature, GoldfishLandTarget.LegendaryCreature]);
            return new(line, parsed, action, tapCreature, legendary, Target: target,
                Power: action == GoldfishLandAction.Pump ? Count(entry, "power", At, 100) : 0,
                Toughness: action == GoldfishLandAction.Pump ? Count(entry, "toughness", At, 100) : 0);
        }

        int count = Count(entry, "count", At, 100);
        GoldfishTokenType? token = action == GoldfishLandAction.CreateToken
            ? TypedChoice(entry, "token", At, Enum.GetValues<GoldfishTokenType>()) : null;
        return new(line, parsed, action, tapCreature, legendary, count, token);
    }
}
