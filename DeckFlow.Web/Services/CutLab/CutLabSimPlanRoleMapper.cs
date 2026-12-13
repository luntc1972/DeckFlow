using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Maps final Cut Lab role keys to the simulator's plan flags.</summary>
internal static class CutLabSimPlanRoleMapper
{
    /// <summary>Enables the simulator's use of final Cut Lab roles.</summary>
    public const string SimFinalRolesFlagKey = "analysis.cut-lab.sim-final-roles";

    /// <summary>Returns plan flags and interaction eligibility for the card's front face.</summary>
    public static (PlanRole Roles, bool IsInteractionSpell) Map(IReadOnlyList<string> roleKeys, string? typeLine)
    {
        bool permanent = !CardTypeLine.IsNonPermanentFront(typeLine);
        PlanRole roles = PlanRole.None;
        bool isInteractionSpell = false;

        foreach (string key in roleKeys)
        {
            switch (key)
            {
                case "payoffs" when permanent:
                    roles |= PlanRole.Payoff;
                    break;
                case "wincons":
                    roles |= PlanRole.TutorCombo;
                    if (permanent)
                    {
                        roles |= PlanRole.Payoff;
                    }
                    break;
                case "engines":
                case "draw" when permanent:
                    roles |= PlanRole.Engine;
                    break;
                case "tutor":
                    roles |= PlanRole.TutorCombo;
                    break;
                case "interaction-targeted":
                case "interaction-mass":
                case "protection":
                    isInteractionSpell = true;
                    if (permanent)
                    {
                        roles |= PlanRole.Interaction;
                    }
                    break;
            }
        }

        return (roles, isInteractionSpell);
    }
}
