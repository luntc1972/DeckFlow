using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    internal sealed record OracleClause(string Text, Trigger? Timing, Effect Effect, bool Shared)
    {
        internal bool Matches(Trigger timing, string action) =>
            (Timing is null || Timing == timing) && Text.Equals(action, StringComparison.OrdinalIgnoreCase);
    }

    private OracleClause Clause(JsonElement item, bool local)
    {
        const string At = "clause";
        string text = Text(item, "text", At);
        if (text != text.Trim() || text.Contains('.') || text.Contains('\n') || text.Contains('\r'))
        {
            Error(At + ".text", "expected one trimmed instruction without its final period");
        }
        string action = Text(item, "action", At, "landsEnterUntapped", "repeatProliferate", "manaAnyColor",
            "poisonOpponents", "createToken", "drawingPlayerLosesLife");
        string[] allowed = ["text", "when", "action"];
        if (!local)
        {
            allowed = [.. allowed, "share"];
        }
        Fields(item, At, action switch
        {
            "landsEnterUntapped" => allowed,
            "createToken" when Has(item, "tokens") => [.. allowed, "tokens", "choose", "count"],
            "createToken" => [.. allowed, "token", "count"],
            _ => [.. allowed, "count"],
        });
        Trigger? timing = Text(item, "when", At, "resolution", "landfall", "otherNontokenCreatureEnters", "opponentDrawsCard", "any") switch
        {
            "resolution" => Trigger.Resolution,
            "landfall" => Trigger.Landfall,
            "otherNontokenCreatureEnters" => Trigger.OtherNontokenCreatureEnters,
            "opponentDrawsCard" => Trigger.OpponentDrawsCard,
            _ => null,
        };
        if (action is "landsEnterUntapped" or "repeatProliferate" && timing != Trigger.Resolution)
        {
            Error(At + ".when", "a continuous effect needs an untriggered instruction");
        }
        if (timing is null && action != "poisonOpponents")
        {
            Error(At + ".when", "only poisonOpponents can inherit arbitrary timing");
        }

        int count = action == "landsEnterUntapped" ? 0 : Count(item, "count", At, 10);
        if ((action == "drawingPlayerLosesLife") != (timing == Trigger.OpponentDrawsCard))
        {
            Error(At + ".when", "drawingPlayerLosesLife requires opponentDrawsCard");
        }
        if (action == "drawingPlayerLosesLife" && !text.Equals($"they lose {count} life", StringComparison.OrdinalIgnoreCase))
        {
            Error(At + ".text", "expected the printed life loss for the drawing opponent");
        }
        if (action == "repeatProliferate" && count < 2)
        {
            Error(At + ".count", "expected at least two repetitions");
        }

        var effect = action switch
        {
            "landsEnterUntapped" => new Effect(EffectKind.UntappedLands, Trigger.Continuous, 0),
            "repeatProliferate" => new Effect(EffectKind.DoubleProliferate, Trigger.Continuous, count),
            "drawingPlayerLosesLife" => new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentDrawsCard, count),
            "manaAnyColor" => new Effect(EffectKind.ColoredMana, timing.GetValueOrDefault(), count),
            "createToken" => new Effect(SelectedResource(), timing.GetValueOrDefault(), count),
            _ => new Effect(EffectKind.PoisonEachOpponent, timing.GetValueOrDefault(), count),
        };
        return new(text, timing, effect, Flag(item, "share", At) == true);

        EffectKind SelectedResource()
        {
            string[] supported = ["food", "treasure"];
            string selected;
            if (Has(item, "tokens"))
            {
                var choices = Items(item, "tokens", At, (token, at) => Choice(token, at, supported));
                if (choices.Length < 2 || choices.Distinct().Count() != choices.Length)
                {
                    Error(At + ".tokens", "expected at least two distinct resources");
                }
                selected = Text(item, "choose", At, choices);
            }
            else
            {
                selected = Text(item, "token", At, supported);
            }
            return selected == "food" ? EffectKind.Food : EffectKind.Treasure;
        }
    }
}
