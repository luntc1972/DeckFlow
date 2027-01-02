using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility RewardAbility(JsonElement item, string at, string line, CardType required, string when, string kind)
    {
        string[] common = ["requires", "when", "kind", "line"];
        switch (when, kind)
        {
            case ("anyTokenMade", "resolutionSequence"):
                Fields(item, at, [.. common, "reset", "steps"]);
                Text(item, "reset", at, "turn");
                var steps = Items(item, "steps", at, SequenceReward);
                const string Prefix = "Whenever a token you control enters, ";
                string[] ordinals = ["first", "second", "third", "fourth", "fifth"];
                if (steps.Length > ordinals.Length)
                {
                    Error(at + ".steps", "at most five ordered rewards are supported");
                }
                string expected = Prefix + string.Join(" ", steps.Take(ordinals.Length).Select((step, i) =>
                    i == 0 ? $"{RewardWords(step, true)} if this is the first time this ability has resolved this turn."
                        : $"If it's the {ordinals[i]} time, {RewardWords(step, false)}."));
                RequireLine(expected);
                return new(line, required, new Effect(EffectKind.ResolutionSequence, Trigger.AnyTokenMade, 1)
                {
                    Rewards = steps,
                })
                {
                    WordingPrefix = Prefix,
                };
            case ("tokenBatchEntered", "draw"):
                Fields(item, at, [.. common, "count", "optional"]);
                int count = Count(item, "count", at, 1);
                if (Flag(item, "optional", at) != true)
                {
                    Error(at + ".optional", "expected an optional draw");
                }
                const string Batch = "Whenever one or more tokens you control enter, ";
                RequireLine(Batch + "you may draw a card.");
                return new(line, required, new Effect(EffectKind.Draw, Trigger.TokenBatchEntered, count) { OptionalDraw = true })
                {
                    WordingPrefix = Batch,
                };
            case ("spellCast", "payForDrain"):
                Fields(item, at, [.. common, "cost", "count", "target", "gain"]);
                RequireLine("Extort");
                Text(item, "target", at, "eachOpponent");
                Text(item, "gain", at, "lifeLost");
                string cost = Text(item, "cost", at, "{W/B}");
                int loss = Count(item, "count", at, 1);
                return new(line, required, new Effect(EffectKind.PayForDrain, Trigger.SpellCast, loss)
                {
                    TriggerPayment = GoldfishCostParser.Parse(cost),
                });
            case ("continuous", "enterTapped"):
                Fields(item, at, [.. common, "controller", "types"]);
                Text(item, "controller", at, "opponent");
                string[] types = Items(item, "types", at, (value, where) => Choice(value, where, ["artifact", "creature"]));
                var affected = types switch
                {
                    ["artifact", "creature"] => CardType.Artifact | CardType.Creature,
                    ["artifact"] => CardType.Artifact,
                    ["creature"] => CardType.Creature,
                    _ => CardType.None,
                };
                if (affected == CardType.None)
                {
                    Error(at + ".types", "expected distinct types in printed order");
                }
                string subject = affected switch
                {
                    CardType.Artifact => "Artifacts",
                    CardType.Creature => "Creatures",
                    _ => "Artifacts and creatures",
                };
                RequireLine($"{subject} your opponents control enter tapped.");
                return new(line, required, new Effect(EffectKind.OpposingEntryTapped, Trigger.Continuous, 1)
                {
                    AffectedTypes = affected,
                });
            case ("firstMain", "chooseLifeModes"):
                Fields(item, at, [.. common, "policy", "reserve", "modes", "unsupported"]);
                RequireLine("At the beginning of your first main phase, choose one or more —");
                Text(item, "policy", at, "affordablePrefix");
                var modes = Items(item, "modes", at, LifeMode);
                var excluded = Has(item, "unsupported")
                    ? Items(item, "unsupported", at, (value, where) => Choice(value, where, [])) : [];
                string[] continuation = [.. modes.Select(mode => mode.Line!), .. excluded];
                if (continuation.Length < 2 || continuation.Distinct().Count() != continuation.Length
                    || continuation.Any(text => !text.StartsWith("• ", StringComparison.Ordinal) || text.Contains('\n')))
                {
                    Error(at, "expected at least two distinct printed mode lines");
                }
                return new(line, required, new Effect(EffectKind.ChooseLifeModes, Trigger.FirstMain, 1)
                {
                    Rewards = modes,
                    ModeLifeReserve = Count(item, "reserve", at, 100),
                })
                {
                    WordingPrefix = "At the beginning of your first main phase, choose",
                    FollowingLines = continuation,
                };
            default:
                return new(line, required, UnknownAbility(at));
        }

        void RequireLine(string expected)
        {
            if (expected != line)
            {
                Error(at + ".line", "expected matching printed instruction, timing and amounts");
            }
        }
    }

    private GoldfishReward SequenceReward(JsonElement item, string at)
    {
        Fields(item, at, "kind", "count");
        var kind = Text(item, "kind", at, "gainLife", "draw", "teamCounters") switch
        {
            "gainLife" => GoldfishRewardKind.GainLife,
            "draw" => GoldfishRewardKind.Draw,
            _ => GoldfishRewardKind.TeamCounters,
        };
        return new(kind, Count(item, "count", at, kind == GoldfishRewardKind.GainLife ? 100 : 1));
    }

    private static string RewardWords(GoldfishReward step, bool first)
    {
        string action = step.Kind switch
        {
            GoldfishRewardKind.GainLife => $"gain {step.Count} life",
            GoldfishRewardKind.Draw => "draw a card",
            _ => "put a +1/+1 counter on each creature you control",
        };
        return first ? "you " + action : action;
    }

    private GoldfishReward LifeMode(JsonElement item, string at)
    {
        string line = Text(item, "line", at);
        string kind = Text(item, "kind", at, "draw", "createToken");
        int life = Count(item, "lifeLoss", at, 100);
        int count = Count(item, "count", at, 1);
        GoldfishTokenType? token = null;
        if (kind == "draw")
        {
            Fields(item, at, "line", "kind", "count", "lifeLoss");
        }
        else
        {
            Fields(item, at, "line", "kind", "token", "count", "lifeLoss");
            token = TypedChoice(item, "token", at, new[] { GoldfishTokenType.Treasure, GoldfishTokenType.Food, GoldfishTokenType.Clue });
        }
        string verb = token.HasValue ? $"Create a {token} token." : "Draw a card.";
        int label = line.IndexOf(" — ", StringComparison.Ordinal);
        if (label <= 2 || line[(label + 3)..] != $"{verb} You lose {life} life.")
        {
            Error(at + ".line", "expected a mode name, one instruction and its life loss");
        }
        return new(token.HasValue ? GoldfishRewardKind.CreateToken : GoldfishRewardKind.Draw, count, life, token, line);
    }
}
