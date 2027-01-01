using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>One storm keyword and the complete instruction copied by its trigger.</summary>
internal sealed record GoldfishCardStorm(string EffectLine, int Loss = 0, int Gain = 0)
{
    internal bool ChooseNewTargets => Loss > 0;

    internal bool Matches(GoldfishCard card, string frontOracle)
    {
        if (!card.IsInstantOrSorcerySpell || card.CastingCost.HasX
            || frontOracle.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                is not [var first, var second])
        {
            return false;
        }

        const string Intro = "Storm (When you cast this spell, copy it for each spell cast before it this turn.";
        const string ProliferateReminder = " (Choose any number of permanents and/or players, then give each another counter of each kind already there.)";
        string keyword = ChooseNewTargets ? Intro + " You may choose new targets for the copies.)" : Intro + ")";
        var (storm, effect) = first is "Storm" || first == keyword ? (first, second) : (second, first);
        return (storm == "Storm" || storm == keyword)
            && (effect == EffectLine || (!ChooseNewTargets && effect == EffectLine + ProliferateReminder))
            && (ChooseNewTargets || card.Effects is [{ Kind: EffectKind.Proliferate, Trigger: Trigger.Resolution }]);
    }
}
