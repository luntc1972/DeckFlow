using System.Collections.Frozen;

namespace DeckFlow.Core.CutLab;

/// <summary>Adds eligible oracle tag roles and tracks their provenance through overrides.</summary>
public static class CutLabTagRoleMerger
{
    /// <summary>Feature flag key that enables merging oracle tag roles into Cut Lab analysis.</summary>
    public const string OracleTagRolesFlagKey = "analysis.cut-lab.oracle-tag-roles";

    /// <summary>Gets the role keys that oracle tags may add.</summary>
    internal static IReadOnlySet<string> EligibleRoles { get; } =
        new[] { "interaction-mass", CutLabRoleKeys.Recursion, "protection", "draw" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Adds eligible index roles that are absent from the hand-assigned roles.</summary>
    internal static (IReadOnlyList<string> Roles, IReadOnlyList<string> TagSourced) Merge(
        IReadOnlyList<string> handRoles, IReadOnlyList<string> indexRoles)
    {
        if (indexRoles.Count == 0)
        {
            return (handRoles, []);
        }

        HashSet<string> added = indexRoles.Where(EligibleRoles.Contains)
            .Except(handRoles, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        if (added.Count == 0)
        {
            return (handRoles, []);
        }

        IReadOnlyList<string> canonicalOrder = CutLabRoleOverrideRules.CanonicalOrder;
        HashSet<string> merged = new(handRoles, StringComparer.Ordinal);
        merged.UnionWith(added);
        merged.Remove(CutLabRoleKeys.Residual);

        return (
            canonicalOrder.Where(merged.Contains).Concat(handRoles.Where(role =>
                merged.Contains(role) && !canonicalOrder.Contains(role, StringComparer.Ordinal))).ToArray(),
            canonicalOrder.Where(added.Contains).ToArray());
    }

    /// <summary>Keeps provenance for effective roles that the override did not explicitly add.</summary>
    internal static IReadOnlyList<string> TagSourcedAfterOverride(
        IReadOnlyList<string> tagSourced, IReadOnlyList<string> effectiveRoles, CutLabRoleOverride? roleOverride)
    {
        if (tagSourced.Count == 0)
        {
            return tagSourced;
        }

        return tagSourced.Intersect(effectiveRoles, StringComparer.Ordinal)
            .Except(roleOverride?.Added ?? [], StringComparer.Ordinal).ToArray();
    }

    /// <summary>Looks up index roles for a parseable oracle ID.</summary>
    internal static IReadOnlyList<string> LookupIndexRoles(IOracleTagRoleIndexProvider provider, string? oracleId) =>
        Guid.TryParse(oracleId, out Guid parsed) ? provider.GetRoles(parsed) : [];
}
