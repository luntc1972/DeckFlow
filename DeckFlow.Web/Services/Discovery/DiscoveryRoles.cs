using DeckFlow.Core.CutLab;
using DeckFlow.Web.Services.CutLab;

namespace DeckFlow.Web.Services.Discovery;

/// <summary>Cut Lab roles supported by card discovery, excluding lands, enablers, and the residual role.</summary>
public static class DiscoveryRoles
{
    /// <summary>Supported roles in discovery order.</summary>
    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly(
        CutLabRoleKeys.Display.Where(role => role is not
            (CutLabRoleKeys.Lands or CutLabRoleKeys.Enablers or CutLabRoleKeys.Residual)).ToArray());
}
