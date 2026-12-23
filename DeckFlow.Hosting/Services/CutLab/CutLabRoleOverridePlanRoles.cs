using DeckFlow.Core.Analysis;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Maps explicit role edits onto the simulator's plan flags.</summary>
internal static class CutLabRoleOverridePlanRoles
{
    /// <summary>Applies touched role families while preserving untouched classifier flags.</summary>
    public static SpellRequirement Apply(SpellRequirement spell, CardFact fact, ManabaseMode mode,
        CutLabRoleOverride roleOverride, IReadOnlyList<string> tagRoles)
    {
        bool isNonPermanentFront = CardTypeLine.IsNonPermanentFront(fact.TypeLine);
        // Only permanent fronts can contribute a draw tag to Engine recalculation.
        IReadOnlyList<string> eligibleTagRoles = isNonPermanentFront && tagRoles.Contains("draw")
            ? tagRoles.Where(role => role != "draw").ToArray()
            : tagRoles;
        var simBase = CutLabTagRoleMerger.Merge(CutLabRoleAssigner.AssignRoles(fact, [], mode), eligibleTagRoles).Roles;
        var effective = CutLabRoleOverrideRules.ApplyToRoles(simBase, roleOverride);
        PlanRole roles = spell.PlanRoles;
        bool interaction = spell.IsInteractionSpell;
        bool finisher = spell.IsFinisher;

        ApplyFlag(PlanRole.Payoff, ["payoffs", "wincons"]);
        ApplyFlag(PlanRole.Engine, ["engines", "draw"]);
        ApplyFlag(PlanRole.TutorCombo, ["tutor"]);
        ApplyFlag(PlanRole.Interaction, ["interaction-targeted", "interaction-mass", "protection"]);

        if (isNonPermanentFront)
        {
            roles &= ~(PlanRole.Payoff | PlanRole.Interaction);
        }

        return spell with
        {
            PlanRoles = roles,
            IsInteractionSpell = interaction,
            IsFinisher = finisher,
        };

        void ApplyFlag(PlanRole flag, string[] keys)
        {
            if (!keys.Any(key => roleOverride.Added.Contains(key) || roleOverride.Removed.Contains(key)))
            {
                return;
            }

            bool present = keys.Any(effective.Contains);
            roles = present ? roles | flag : roles & ~flag;
            if (flag == PlanRole.Interaction)
            {
                interaction = present;
            }
            else if (flag == PlanRole.Payoff)
            {
                finisher = present;
            }
        }
    }
}
