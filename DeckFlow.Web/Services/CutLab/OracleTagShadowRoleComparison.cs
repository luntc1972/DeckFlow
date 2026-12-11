namespace DeckFlow.Web.Services.CutLab;

/// <summary>Counts and disagreement examples for one mapped role.</summary>
/// <param name="Role">Mapped role key.</param>
/// <param name="Both">Cards assigned by both sources.</param>
/// <param name="HandOnly">Cards assigned only by the hand-written assigner.</param>
/// <param name="TagOnly">Cards assigned only by the tag index.</param>
/// <param name="HandOnlyExamples">Ranked hand-only examples.</param>
/// <param name="TagOnlyExamples">Ranked tag-only examples.</param>
/// <param name="HandOnlyDisagreements">All ranked hand-only cards.</param>
/// <param name="TagOnlyDisagreements">All ranked tag-only cards.</param>
public sealed record OracleTagShadowRoleComparison(string Role, int Both, int HandOnly, int TagOnly,
    IReadOnlyList<OracleTagShadowCard> HandOnlyExamples, IReadOnlyList<OracleTagShadowCard> TagOnlyExamples,
    IReadOnlyList<OracleTagShadowCard> HandOnlyDisagreements, IReadOnlyList<OracleTagShadowCard> TagOnlyDisagreements)
{
    /// <summary>Gets intersection divided by union, or zero for an empty union.</summary>
    public double Agreement => Both + HandOnly + TagOnly == 0 ? 0 : (double)Both / (Both + HandOnly + TagOnly);
}
