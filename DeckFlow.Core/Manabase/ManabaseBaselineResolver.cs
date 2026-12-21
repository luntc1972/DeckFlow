namespace DeckFlow.Core.Manabase;

/// <summary>
/// Pure bracket-fallback and community-baseline selection rules for the mana-base analysis. The
/// Web analyzer keeps the feature-flag read and stage timing and hands this resolver the provider
/// (or null when the baseline flag is off).
/// </summary>
internal static class ManabaseBaselineResolver
{
    // Decide the baseline bracket AND how it was chosen in one place, so the value and its
    // provenance label can never disagree. Casual defaults to tier 2, Focused to tier 3, and Cedh to tier 5
    // when no explicit bracket is given (Fallback); an explicit options.Bracket is an Override
    // (the controller sets it from classification / the selector in Increment 1b).
    internal static (int Tier, bool CedhIntent, ManabaseBracketSource Source) ResolveBaseline(ManabaseAnalysisOptions options)
    {
        bool cedhIntent = options.CedhIntent || options.Mode == ManabaseMode.Cedh;
        if (options.Bracket is int explicitBracket)
        {
            return (explicitBracket, cedhIntent, options.BracketSource ?? ManabaseBracketSource.Override);
        }

        return (ManabaseModeDefaults.GetFallbackTier(options.Mode), cedhIntent, ManabaseBracketSource.Fallback);
    }

    /// <summary>
    /// Builds the community baseline for a resolved bracket, or null when there is no provider, no
    /// bracket row, or the commander-keyed cEDH meta range supersedes it.
    /// </summary>
    /// <param name="baseline">The baseline provider, or null when the baseline flag is off or no provider is registered.</param>
    /// <param name="tier">The resolved baseline bracket.</param>
    /// <param name="cedhIntent">Whether cEDH intent selected the row.</param>
    /// <param name="bracketSource">How the bracket was chosen.</param>
    /// <param name="commanderNames">Resolved commander names (1 lone, 2 partner pair).</param>
    /// <param name="report">The analysis report, read only for its cEDH meta-range suppression.</param>
    internal static ManabaseCommunityBaseline? BuildCommunityBaseline(
        IManabaseBaselineProvider? baseline,
        int tier,
        bool cedhIntent,
        ManabaseBracketSource bracketSource,
        IReadOnlyList<string> commanderNames,
        ManabaseReport report)
    {
        if (baseline is null)
        {
            return null;
        }

        var (rowNumber, isApproximate) = ManabaseBaselineRowMapper.Map(tier, cedhIntent, baseline.BracketScale);
        ManabaseBracketBaseline? row = baseline.TryGetBracketBaseline(rowNumber);
        if (row is null)
        {
            return null;
        }

        // The commander-keyed cEDH meta range (CedhLandBaselineProvider) supersedes the community
        // line — never show two differently-sourced community baselines at once. This predicate must
        // mirror the view's meta-range render condition MEMBER-FOR-MEMBER.
        // Suppression = the range renders.
        if (report.HasCedhMetaRange)
        {
            return null;
        }

        // Commander cell participates only at brackets 2-3: dump means are bracket-agnostic and the
        // EDHREC population is casual-dominated, so a popular commander's mean would drown the
        // optimized/cEDH bracket signal.
        ManabaseCommanderBaseline? commanderRow = tier is 2 or 3 && commanderNames.Count is 1 or 2
            ? baseline.TryGetCommanderBaseline(commanderNames)
            : null;

        ManabaseBaselineResult weighted = ManabaseBaselineWeighting.Compute(
            commanderRow?.AvgLands, null, null, commanderRow?.DeckCount ?? 0,
            row.AvgLands, null, null);

        bool commanderContributed = weighted.Lands.Source
            is ManabaseBaselineSource.Commander or ManabaseBaselineSource.Blended;

        return new ManabaseCommunityBaseline
        {
            Bracket = tier,
            CedhIntent = cedhIntent,
            ApproximateOldRow = isApproximate && weighted.Lands.Source != ManabaseBaselineSource.Commander ? rowNumber : null,
            AvgLands = weighted.Lands.Value ?? row.AvgLands,
            DeckCount = commanderContributed ? commanderRow!.DeckCount : row.DeckCount,
            Source = commanderContributed ? ManabaseBaselineSnapshot.EdhrecAveragesSource : row.Source,
            BracketSource = bracketSource,
            ValueSource = weighted.Lands.Source,
            CommanderDisplayName = commanderContributed
                ? commanderRow!.PartnerName is null ? commanderRow.Name : $"{commanderRow.Name} + {commanderRow.PartnerName}"
                : null,
        };
    }
}
