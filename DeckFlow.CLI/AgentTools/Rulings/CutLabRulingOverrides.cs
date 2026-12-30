using DeckFlow.Core.CutLab;

namespace DeckFlow.CLI.AgentTools.Rulings;

/// <summary>Maps saved deck rulings to Cut Lab analysis inputs.</summary>
internal static class CutLabRulingOverrides
{
    /// <summary>Converts saved rulings to role overrides in their original order.</summary>
    internal static IReadOnlyList<CutLabRoleOverride> ToRoleOverrides(IReadOnlyList<DeckRuling> rulings) =>
        rulings.Select(ruling => new CutLabRoleOverride
        {
            Name = ruling.Name,
            Added = ruling.Add,
            Removed = ruling.Remove,
        }).ToArray();

    /// <summary>Creates the Cut Lab prior state with the supplied role overrides.</summary>
    internal static CutLabState ToPriorState(IReadOnlyList<CutLabRoleOverride> overrides) =>
        // Why: The empty state uses Core's current bracket scale.
        CutLabStateSerializer.Deserialize(null) with { RoleOverrides = overrides };
}
