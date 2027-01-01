using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed record GoldfishReanimation(CardType Type, string Text, int ReducePower, bool LoseLife, bool SacrificeOnLeave)
{
    internal bool IsAura => (Type & CardType.Aura) != 0;
}

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishReanimation ReadReanimation(JsonElement item)
    {
        const string At = "reanimation";
        string[] common = ["type", "lines", "when", "target", "from", "policy"];
        bool aura = Text(item, "type", At, "aura", "sorcery") == "aura";
        Text(item, "target", At, "creatureCard");
        Text(item, "from", At, "anyGraveyard");
        Text(item, "policy", At, "ownHighestManaValue");
        string[] lines = Items(item, "lines", At, (value, field) => Choice(value, field, []));
        if (lines.Length != (aura ? 3 : 1) || lines.Any(line => line.Trim() != line || line.IndexOfAny(['\r', '\n']) >= 0))
        {
            Error(At + ".lines", "expected one printed line per instruction");
        }
        string text = string.Join('\n', lines);
        if (!aura)
        {
            Fields(item, At, [.. common, "loseLife"]);
            Text(item, "when", At, "resolve");
            Text(item, "loseLife", At, "manaValue");
            return new(CardType.Sorcery, text, 0, true, false);
        }

        Fields(item, At, [.. common, "attach", "reducePower", "onLeave"]);
        Text(item, "when", At, "selfEnters");
        Text(item, "onLeave", At, "sacrifice");
        int reduction = Count(item, "reducePower", At, 100);
        bool attached = Flag(item, "attach", At) == true;
        if (!attached || !text.EndsWith($"-{reduction}/-0.", StringComparison.Ordinal))
        {
            Error(At, "expected attachment and the printed power adjustment");
        }
        return new(CardType.Enchantment | CardType.Aura, text, reduction, false, true);
    }
}
