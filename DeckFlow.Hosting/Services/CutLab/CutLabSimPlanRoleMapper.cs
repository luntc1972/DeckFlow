using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Maps final Cut Lab role keys to the simulator's plan flags.</summary>
internal static class CutLabSimPlanRoleMapper
{
    /// <summary>Enables the simulator's use of final Cut Lab roles.</summary>
    public const string SimFinalRolesFlagKey = "analysis.cut-lab.sim-final-roles";

    /// <summary>Returns front-face plan flags and instant-speed interaction eligibility.</summary>
    public static (PlanRole Roles, bool IsInteractionSpell) Map(IReadOnlyList<string> roleKeys, string? typeLine,
        bool isInstantSpeed)
        => Map(roleKeys, typeLine, isInstantSpeed, out _);

    /// <summary>Also reports payoff merit before the permanent gate.</summary>
    public static (PlanRole Roles, bool IsInteractionSpell) Map(IReadOnlyList<string> roleKeys, string? typeLine,
        bool isInstantSpeed, out bool payoffMeritPreGate)
    {
        bool permanent = !CardTypeLine.IsNonPermanentFront(typeLine);
        PlanRole roles = PlanRole.None;
        bool isInteractionSpell = false;
        payoffMeritPreGate = false;

        foreach (string key in roleKeys)
        {
            switch (key)
            {
                case CutLabRoleKeys.Payoffs:
                    payoffMeritPreGate = true;
                    if (permanent)
                    {
                        roles |= PlanRole.Payoff;
                    }
                    break;
                case CutLabRoleKeys.Wincons:
                    payoffMeritPreGate = true;
                    roles |= PlanRole.TutorCombo;
                    if (permanent)
                    {
                        roles |= PlanRole.Payoff;
                    }
                    break;
                case CutLabRoleKeys.Engines:
                case CutLabRoleKeys.Draw when permanent:
                    roles |= PlanRole.Engine;
                    break;
                case CutLabRoleKeys.Tutor:
                    roles |= PlanRole.TutorCombo;
                    break;
                case CutLabRoleKeys.InteractionTargeted:
                case CutLabRoleKeys.InteractionMass:
                case CutLabRoleKeys.Protection:
                    isInteractionSpell = isInstantSpeed;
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
