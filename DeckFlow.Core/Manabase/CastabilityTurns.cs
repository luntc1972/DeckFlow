namespace DeckFlow.Core.Manabase;

/// <summary>Calculates on-curve turns and generic reductions for classified spells.</summary>
public static class CastabilityTurns
{
    /// <summary>
    /// REDUCE-01: the spell's effective on-curve turn after applicable always-on reducers. Never
    /// drops below the spell's total colored pips, and caps the total generic reduction at 2.
    /// A reducer only applies when its own mana value is below the spell's (deployable first).
    /// </summary>
    public static int EffectiveTurn(SpellRequirement spell, IReadOnlyList<CostReducer> reducers, bool colorlessSnow)
    {
        int totalPips = spell.Pips.Where(p => p.Key != ManaColor.Colorless).Sum(p => p.Value);
        if (colorlessSnow)
        {
            totalPips += spell.TrueColorlessPips + spell.SnowPips;
        }

        int floor = Math.Max(1, totalPips);
        int applicable = GenericReduction(spell, reducers);
        return Math.Max(floor, spell.ManaValue - applicable);
    }

    /// <summary>
    /// REDUCE-01: the total generic mana shaved off this spell by applicable always-on reducers,
    /// capped at 2. A reducer applies only when its scope matches the spell and its own mana value
    /// is below the spell's (it must be deployable first). Shared by <see cref="EffectiveTurn"/> and
    /// the castability simulator so the table and the color verdict use the same reduction.
    /// </summary>
    public static int GenericReduction(SpellRequirement spell, IReadOnlyList<CostReducer> reducers)
    {
        if (reducers.Count == 0)
        {
            return 0;
        }

        int applicable = 0;
        foreach (CostReducer reducer in reducers)
        {
            if (reducer.SourceManaValue >= spell.ManaValue)
            {
                continue;
            }

            if (!ScopeMatches(reducer.Scope, spell.Kinds))
            {
                continue;
            }

            applicable += reducer.GenericReduction;
        }

        return Math.Min(2, applicable);
    }

    private static bool ScopeMatches(ReductionScope scope, SpellKinds kinds) => scope switch
    {
        ReductionScope.All => true,
        ReductionScope.InstantSorcery => (kinds & (SpellKinds.Instant | SpellKinds.Sorcery)) != 0,
        ReductionScope.Creature => (kinds & SpellKinds.Creature) != 0,
        ReductionScope.Artifact => (kinds & SpellKinds.Artifact) != 0,
        _ => false,
    };
}
