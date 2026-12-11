using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Compares single-card hand roles with mapped oracle tag roles without side effects.</summary>
public static class OracleTagShadowComparer
{
    /// <summary>Scores mapped roles and retains the highest-ranked disagreement examples.</summary>
    /// <param name="cards">Cards in the comparison slice.</param>
    /// <param name="getRoles">Mapped role lookup by oracle identifier.</param>
    /// <param name="mappedRoleKeys">Distinct roles represented by the curated map.</param>
    /// <param name="examples">Maximum examples per role and disagreement bucket.</param>
    /// <exception cref="ArgumentOutOfRangeException">The example limit is negative.</exception>
    public static OracleTagShadowComparison Compare(IEnumerable<OracleTagShadowCard> cards,
        Func<Guid, IReadOnlyList<string>> getRoles, IReadOnlyCollection<string> mappedRoleKeys, int examples = 25)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(examples);
        var keys = mappedRoleKeys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var both = new int[keys.Length];
        var handOnly = keys.Select(_ => new List<OracleTagShadowCard>()).ToArray();
        var tagOnly = keys.Select(_ => new List<OracleTagShadowCard>()).ToArray();
        var count = 0;
        var missing = 0;
        foreach (var card in cards)
        {
            count++;
            var hand = CutLabRoleAssigner.AssignRoles(card.Fact, [], ManabaseMode.Cedh);
            var tags = getRoles(card.OracleId);
            if (tags.Count == 0) missing++;
            for (var i = 0; i < keys.Length; i++)
            {
                var h = hand.Contains(keys[i]);
                var t = tags.Contains(keys[i]);
                if (h && t) both[i]++;
                else if (h) handOnly[i].Add(card);
                else if (t) tagOnly[i].Add(card);
            }
        }

        static IReadOnlyList<OracleTagShadowCard> Rank(List<OracleTagShadowCard> bucket) =>
            Array.AsReadOnly(bucket.OrderBy(card => card.EdhrecRank is null)
                .ThenBy(card => card.EdhrecRank).ThenBy(card => card.Name, StringComparer.Ordinal).ToArray());
        IReadOnlyList<OracleTagShadowCard> Examples(IReadOnlyList<OracleTagShadowCard> ranked) =>
            Array.AsReadOnly(ranked.Take(examples).ToArray());
        var roles = keys.Select((key, i) =>
        {
            var rankedHand = Rank(handOnly[i]);
            var rankedTag = Rank(tagOnly[i]);
            return new OracleTagShadowRoleComparison(key, both[i], rankedHand.Count, rankedTag.Count,
                Examples(rankedHand), Examples(rankedTag), rankedHand, rankedTag);
        }).ToArray();
        var unmapped = CutLabRoleKeys.Display.Where(key => key != CutLabRoleKeys.Residual && !keys.Contains(key)).ToArray();
        return new OracleTagShadowComparison(count, missing, Array.AsReadOnly(roles), Array.AsReadOnly(unmapped));
    }
}
