using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Manabase;

/// <summary>Maps resolved Commander tiers to rows on a baseline's bracket scale.</summary>
public static class ManabaseBaselineRowMapper
{
    /// <summary>
    /// The December 2026 scale uses the tier directly. On the old scale, tiers 1 and 2
    /// use exact row 2, tiers 3 and 4 use approximate rows 3 and 4 respectively, and tier 5
    /// uses exact row 5 with cEDH intent or approximate row 4 without it.
    /// </summary>
    /// <param name="tier">Resolved Commander tier from 1 through 5.</param>
    /// <param name="cedhIntent">Whether the player explicitly chose cEDH.</param>
    /// <param name="scale">Bracket scale used by the baseline.</param>
    /// <returns>The baseline row and whether it is an approximation.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tier"/> is outside 1 through 5.</exception>
    public static (int Row, bool IsApproximate) Map(int tier, bool cedhIntent, ManabaseBaselineScale scale)
    {
        return tier switch
        {
            >= 1 and <= CommanderRuleset.CedhTierNumber when scale == ManabaseBaselineScale.December2026 => (tier, false),
            1 or 2 => (2, false),
            3 => (3, true),
            4 => (4, true),
            CommanderRuleset.CedhTierNumber when cedhIntent => (5, false),
            CommanderRuleset.CedhTierNumber => (4, true),
            // Why: Callers pass resolved tiers from 1 through 5. Throwing surfaces an invalid tier.
            _ => throw new ArgumentOutOfRangeException(nameof(tier))
        };
    }
}
