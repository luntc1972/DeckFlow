namespace DeckFlow.Web.Services.CutLab;

/// <summary>Single-card comparison results for a report slice.</summary>
/// <param name="CardCount">Number of cards compared.</param>
/// <param name="NoMappedTagRoles">Cards absent from the mapped role lookup.</param>
/// <param name="Roles">Scored mapped roles.</param>
/// <param name="UnmappedRoles">Roles without mappings, excluded from scoring.</param>
public sealed record OracleTagShadowComparison(int CardCount, int NoMappedTagRoles,
    IReadOnlyList<OracleTagShadowRoleComparison> Roles, IReadOnlyList<string> UnmappedRoles);
