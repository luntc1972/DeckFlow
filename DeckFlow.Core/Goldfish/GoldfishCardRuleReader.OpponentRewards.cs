using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility OpponentRewards(JsonElement item, string at, string line, CardType required, bool each)
    {
        Fields(item, at, "line", "requires", "when", "kind", "rewards");
        var rewards = Items(item, "rewards", at, (entry, key) =>
        {
            Fields(entry, key, "action", "watch", "minimum");
            bool draw = Text(entry, "action", key, "draw", "treasure") == "draw";
            bool watchDraws = Text(entry, "watch", key, "draw", "landEntry") == "draw";
            int minimum = Count(entry, "minimum", key, 100);
            return new GoldfishEndStepReward(draw, watchDraws, minimum);
        });
        string prefix = each ? "At the beginning of each end step, " : "At the beginning of your end step, ";
        if (rewards.Length is < 1 or > 2 || line != prefix + string.Join(", then ", rewards.Select(r => r.Instruction)) + ".")
        {
            Error(at + ".line", "expected one or two exact end-step rewards in printed order");
        }
        return new(line, required, new Effect(EffectKind.PerOpponentRewards, Trigger.EndStep, 1)
        {
            EachEndStep = each,
            EndStepRewards = Array.AsReadOnly(rewards),
        })
        {
            WordingPrefix = line.TrimEnd('.'),
        };
    }
}
