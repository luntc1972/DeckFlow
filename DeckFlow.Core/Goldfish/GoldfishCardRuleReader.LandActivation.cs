using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private int ArtifactThreshold(JsonElement entry, string at, string line, bool upkeep = false)
    {
        if (!upkeep && !Has(entry, "minimumArtifacts") && !(line.Contains("Activate only if", StringComparison.Ordinal)
            && line.Contains("artifact", StringComparison.OrdinalIgnoreCase)))
        {
            return 0;
        }

        const string Threshold = @"(?<count>[1-9][0-9]{0,2}|one|two|three|four|five|six|seven|eight|nine|ten) or more artifacts";
        string pattern = upkeep ? @"\AAt the beginning of your upkeep, if you control " + Threshold + ", "
            : @"\bActivate only if you control " + Threshold + @"\.\z";
        var printed = Regex.Match(line, pattern);
        int value = Count(entry, "minimumArtifacts", at, 100);
        if (!printed.Success || GoldfishOracle.Count(printed.Groups["count"].Value) != value)
        {
            Error(at + ".minimumArtifacts", "expected the printed artifact threshold");
        }
        return value;
    }

    private GoldfishLandActivation LandActivation(JsonElement entry, string card)
    {
        const string At = "landActivation";
        var action = TypedChoice(entry, "action", At, Enum.GetValues<GoldfishLandAction>());
        Fields(entry, At, action switch
        {
            GoldfishLandAction.Animate => ["line", "cost", "tap", "action", "power", "toughness", "duration",
                "artifact", "flying", "infect", "subtypes", "allCreatureTypes"],
            GoldfishLandAction.Scry => ["line", "cost", "tap", "tapCreature", "condition", "action", "count"],
            GoldfishLandAction.CreateToken => ["line", "cost", "tap", "tapCreature", "condition", "action", "count", "token",
                "sacrifice", "minimumArtifacts", "policy"],
            GoldfishLandAction.SearchToHand => ["line", "cost", "tap", "sacrifice", "action", "type", "minimumArtifacts"],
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
        bool sacrifice = Flag(entry, "sacrifice", At) == true;
        int minimumArtifacts = ArtifactThreshold(entry, At, line);
        string prefix = cost + (tapSource ? ", {T}" : "") + (tapCreature ? ", Tap an untapped creature you control" : "");
        if (sacrifice)
        {
            prefix += ", Sacrifice " + (line.StartsWith(prefix + ", Sacrifice this land: ", StringComparison.Ordinal) ? "this land" : card);
        }
        prefix += ": ";
        bool scales = Regex.IsMatch(cost, @"\A(?:\{X\}){1,4}\z");
        if ((!scales && !Regex.IsMatch(cost, @"\A(?:\{[1-9][0-9]?\})?(?:\{[WUBRGC]\}){0,10}\z"))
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

        if (scales && (action != GoldfishLandAction.CreateToken || tapCreature || !sacrifice || Text(entry, "count", At, "X") != "X"))
        {
            Error(At + ".cost", "X requires a tap and sacrifice token ability with count X");
        }
        if (action == GoldfishLandAction.SearchToHand)
        {
            var type = TypedChoice(entry, "type", At, new[] { CardType.Artifact, CardType.Creature, CardType.Instant, CardType.Sorcery });
            return new(line, parsed, action, false, false)
            {
                SearchType = type,
                Sacrifice = sacrifice,
                MinimumArtifacts = minimumArtifacts,
            };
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

        GoldfishLandActivationPolicy? policy = null;
        if (Has(entry, "policy"))
        {
            const string PolicyAt = At + ".policy";
            if (!scales)
            {
                Error(PolicyAt, "expected an X token ability");
            }
            var selection = Get(entry, "policy");
            Fields(selection, PolicyAt, "afterCombat", "minimumLands", "minimumX");
            policy = new(Flag(selection, "afterCombat", PolicyAt) == true,
                Count(selection, "minimumLands", PolicyAt, 100), Count(selection, "minimumX", PolicyAt, 100));
        }
        int count = scales ? 0 : Count(entry, "count", At, 100);
        GoldfishTokenType? token = action == GoldfishLandAction.CreateToken
            ? TypedChoice(entry, "token", At, Enum.GetValues<GoldfishTokenType>()) : null;
        return new(line, parsed, action, tapCreature, legendary, count, token)
        {
            Sacrifice = sacrifice,
            MinimumArtifacts = minimumArtifacts,
            XSymbols = scales ? cost.Length / 3 : 0,
            Policy = policy,
        };
    }
}
