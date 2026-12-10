using DeckFlow.Web.Services.CutLab;

namespace DeckFlow.Web.Services.Discovery;

/// <summary>Cut Lab roles supported by card discovery, excluding lands and the residual role.</summary>
public static class DiscoveryRoles
{
    /// <summary>Supported roles in discovery order.</summary>
    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly(new[]
    {
        CutLabRoleKeys.Ramp,
        CutLabRoleKeys.Draw,
        CutLabRoleKeys.InteractionTargeted,
        CutLabRoleKeys.InteractionMass,
        CutLabRoleKeys.Protection,
        CutLabRoleKeys.Engines,
        CutLabRoleKeys.Payoffs,
        CutLabRoleKeys.Wincons,
        CutLabRoleKeys.Tutor,
        CutLabRoleKeys.Recursion,
        CutLabRoleKeys.Stax
    });
}
