namespace DeckFlow.Web.Services.CutLab;

/// <summary>Counts and ranked disagreements for one mapped role.</summary>
/// <param name="Role">Mapped role key.</param>
/// <param name="Both">Cards assigned by both sources.</param>
/// <param name="HandOnlyDisagreements">All ranked hand-only cards.</param>
/// <param name="TagOnlyDisagreements">All ranked tag-only cards.</param>
public sealed record OracleTagShadowRoleComparison(string Role, int Both,
    IReadOnlyList<OracleTagShadowCard> HandOnlyDisagreements, IReadOnlyList<OracleTagShadowCard> TagOnlyDisagreements)
{
    /// <summary>All ranked cards assigned by both sources.</summary>
    public IReadOnlyList<OracleTagShadowCard> BothCards { get; init; } = [];

    /// <summary>Gets the count assigned only by the hand-written assigner.</summary>
    public int HandOnly => HandOnlyDisagreements.Count;

    /// <summary>Gets the count assigned only by the tag index.</summary>
    public int TagOnly => TagOnlyDisagreements.Count;

    /// <summary>Gets intersection divided by union, or zero for an empty union.</summary>
    public double Agreement
    {
        get
        {
            var union = Both + HandOnly + TagOnly;
            return union == 0 ? 0 : (double)Both / union;
        }
    }
}
