using DeckFlow.Core.Analysis;
using DeckFlow.Core.Commander;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Research;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.Manabase;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Pure bracket- and play-experience-derived default floor rules for the nine Cut Lab roles.</summary>
public static class CutLabFloorDefaults
{
    // Why: these generalize the design spec's worked examples (combo raises tutoring and protection;
    // combat raises the wincon creature count) across all twelve strategies. Values stay deliberately
    // small because bracket bands and commander p25 remain the base; the omitted land role is resolved
    // through ResolveLandsDefault's separate Phase 2 baseline chain.
    internal static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> PlanFloorDeltas =
        new Dictionary<string, IReadOnlyDictionary<string, int>>(StringComparer.OrdinalIgnoreCase)
        {
            ["combo"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["protection"] = 1, ["wincons"] = 1 },
            ["aristocrats"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["engines"] = 1, ["payoffs"] = 1 },
            ["voltron"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["protection"] = 2 },
            ["tokens"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["payoffs"] = 1 },
            ["spellslinger"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["draw"] = 1 },
            ["stax"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["interaction-mass"] = 1, ["protection"] = 1 },
            ["reanimator"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["engines"] = 1 },
            ["landfall"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["ramp"] = 1 },
            ["lifegain"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["payoffs"] = 1 },
            ["counters"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["payoffs"] = 1 },
            ["combat"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["wincons"] = 1 },
            ["control"] = new Dictionary<string, int>(StringComparer.Ordinal) { ["interaction-targeted"] = 1, ["interaction-mass"] = 1 },
        };

    /// <summary>[ASSUMED] Fallback lands floor when no baseline row is available.</summary>
    public const int FallbackLands = 36;

    /// <summary>Resolves all nine Cut Lab role floors in stable role order, merging in any user overrides.</summary>
    /// <param name="declaredBracket">User-declared bracket, when present.</param>
    /// <param name="playExperience">User-declared play-experience string.</param>
    /// <param name="commanderManaValue">Resolved commander mana value used to set the ramp floor only.</param>
    /// <param name="commanderNames">Resolved commander names for optional cEDH lands baseline lookup.</param>
    /// <param name="baseline">Optional bundled per-bracket baseline provider.</param>
    /// <param name="cedhBaseline">Optional commander-keyed cEDH lands baseline provider.</param>
    /// <param name="roleFloorBaseline">Optional commander-keyed role-floor baseline provider.</param>
    /// <param name="priorFloors">Previously persisted user floor entries from the working session.</param>
    /// <param name="planProfile">Optional checked generic strategies that can raise their named role floors.</param>
    /// <returns>One resolved floor row per Cut Lab role.</returns>
    public static IReadOnlyList<CutLabResolvedFloor> ResolveDefaults(
        int? declaredBracket,
        string playExperience,
        double commanderManaValue,
        IReadOnlyList<string> commanderNames,
        IManabaseBaselineProvider? baseline,
        ICedhLandBaselineProvider? cedhBaseline,
        IRoleFloorBaselineProvider? roleFloorBaseline,
        IReadOnlyList<CutLabRoleFloor> priorFloors,
        CutLabPlanProfile? planProfile = null)
    {
        ArgumentNullException.ThrowIfNull(playExperience);
        ArgumentNullException.ThrowIfNull(commanderNames);
        ArgumentNullException.ThrowIfNull(priorFloors);

        IReadOnlyDictionary<string, int> planDeltas = ResolvePlanDeltas(planProfile);

        var (tier, cedhIntent, bracketWasFallback) = CutLabFloorPolicy.ResolveBracket(declaredBracket, playExperience);
        var (oldBandRow, bandIsApproximate) = ManabaseBaselineRowMapper.Map(tier, cedhIntent, ManabaseBaselineScale.Old);
        var landRow = ManabaseBaselineRowMapper.Map(tier, cedhIntent, baseline?.BracketScale ?? ManabaseBaselineScale.Old);
        var (landsDefault, approximateLandRow) = ResolveLandsDefault(tier, cedhIntent, landRow, commanderNames, baseline, cedhBaseline);
        int rampDefault = ManabaseRampDrawBudgetCalculator.CalculateTargetRamp(commanderManaValue);
        // Why: The draw floor follows the Manabase draw band minimum (user decision 2026-11-12)
        // so both tools state one draw number; the old fixed-sum split had no citation.
        // Ramp and draw remain independent minimums and may sum past any slot budget.
        int drawDefault = ManabaseRampDrawBudgetCalculator.DrawBandMin;

        Dictionary<string, CutLabRoleFloor> userOverrides = GetUserOverrides(priorFloors);
        List<CutLabResolvedFloor> resolved = [];

        foreach (string role in CutLabFloorRules.RoleKeys)
        {
            int bracketValue = role switch
            {
                "lands" => landsDefault,
                "ramp" => rampDefault,
                "draw" => drawDefault,
                _ => GetBracketBand(role, oldBandRow),
            };
            int? approximateOldRow = role switch
            {
                "lands" => approximateLandRow,
                "ramp" or "draw" => null,
                _ => bandIsApproximate ? oldBandRow : null,
            };
            int? commanderValue = null;
            // Why: lands is deliberately excluded because the Phase 2 Postgres arm measured distinct
            // land names rather than land count, and interaction-mass/protection are out of scope for
            // insufficient breadth. RoleFloorBaseline.AdoptedRoleKeys is the single source of the six
            // commander-aware GO roles.
            if (roleFloorBaseline is not null
                && RoleFloorBaseline.AdoptedRoleKeys.Contains(role, StringComparer.OrdinalIgnoreCase)
                && roleFloorBaseline.TryGetRoleFloor(commanderNames, role, out int commanderFloor))
            {
                commanderValue = commanderFloor;
            }

            // Use the higher minimum so the commander baseline can raise the bracket minimum.
            // Keep both values visible so users can see which one set the default.
            int effectiveDefault = Math.Max(bracketValue, commanderValue ?? 0);
            int planDelta = planDeltas[role];
            effectiveDefault = Math.Clamp(effectiveDefault + planDelta, 0, CutLabFloorPolicy.MaxFloor);

            bool isUserSet = userOverrides.TryGetValue(role, out CutLabRoleFloor? overrideFloor);
            resolved.Add(new CutLabResolvedFloor
            {
                Role = role,
                Floor = isUserSet ? overrideFloor!.Floor : effectiveDefault,
                IsUserSet = isUserSet,
                DefaultValue = effectiveDefault,
                BracketValue = bracketValue,
                CommanderValue = commanderValue,
                ResolvedBracket = tier,
                ApproximateOldRow = commanderValue > bracketValue ? null : approximateOldRow,
                BracketWasFallback = bracketWasFallback,
                PlanDelta = planDelta,
            });
        }

        return resolved;
    }

    /// <summary>Resolves checked strategy raises, composing overlapping role deltas by maximum.</summary>
    internal static IReadOnlyDictionary<string, int> ResolvePlanDeltas(CutLabPlanProfile? planProfile)
    {
        var resolved = CutLabFloorRules.RoleKeys.ToDictionary(role => role, _ => 0, StringComparer.Ordinal);
        if (planProfile is null)
        {
            return resolved;
        }

        foreach (string slug in CutLabArchetypeCatalog.EffectiveStrategies(planProfile))
        {
            if (!DeckPlanStrategyCatalog.TryGetBySlug(slug, out DeckPlanStrategyEntry strategy)
                || !PlanFloorDeltas.TryGetValue(strategy.Slug, out IReadOnlyDictionary<string, int>? deltas))
            {
                continue;
            }

            foreach ((string role, int delta) in deltas)
            {
                // Why: table entries are hand-maintained and must never turn a configuration typo into a render-path 500.
                if (!resolved.ContainsKey(role))
                {
                    continue;
                }

                resolved[role] = Math.Max(resolved[role], delta);
            }
        }

        return resolved;
    }

    /// <summary>Returns the targeted-interaction 25th percentile for the mapped old-scale row.</summary>
    internal static int GetDefaultInteractionTargetedFloor(int oldBandRow) => oldBandRow switch
    {
        2 or 3 or 4 => 9,
        _ => 11,
    };

    /// <summary>Returns the mass-interaction median for the mapped old-scale row.</summary>
    internal static int GetDefaultInteractionMassFloor(int oldBandRow) => oldBandRow switch
    {
        2 or 3 or 4 => 1,
        _ => 0,
    };

    /// <summary>Returns the built-in role minimum for the mapped old-scale row.</summary>
    /// <remarks>
    /// Most interaction, protection, engine, and win-condition minimums use the 25th percentile
    /// of 35,209 decks in brackets 2–5 whose owners set a bracket, measured on 2026-12-26
    /// using the pre-December-2026 bracket scale.
    /// Mass interaction uses the median because its 25th percentile is zero.
    /// For row 2 win conditions, the owner chose a minimum of 2 where the 25th percentile is 1,
    /// so the redundant finisher finding (minimum + 3) still starts at 5.
    /// </remarks>
    private static int GetBracketBand(string role, int oldBandRow)
    {
        return role switch
        {
            "interaction-targeted" => GetDefaultInteractionTargetedFloor(oldBandRow),
            "interaction-mass" => GetDefaultInteractionMassFloor(oldBandRow),
            // Why: tutors are user-configurable but have no default demand.
            "tutor" => 0,
            "protection" => 1,
            "engines" => oldBandRow switch { 2 or 3 or 4 => 5, _ => 4 },
            // Retain the existing product values pending the payoff label fix.
            "payoffs" => oldBandRow switch { 2 => 4, 3 => 5, 4 => 6, _ => 6 },
            "wincons" => oldBandRow switch { 2 or 3 => 2, 4 => 4, _ => 7 },
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unsupported Cut Lab role key."),
        };
    }

    private static Dictionary<string, CutLabRoleFloor> GetUserOverrides(IReadOnlyList<CutLabRoleFloor> priorFloors)
    {
        Dictionary<string, CutLabRoleFloor> overrides = new(StringComparer.OrdinalIgnoreCase);
        foreach (CutLabRoleFloor floor in priorFloors)
        {
            if (!floor.IsUserSet || !CutLabFloorRules.RoleKeys.Contains(floor.Role, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            overrides[floor.Role] = floor;
        }

        return overrides;
    }

    private static (int Value, int? ApproximateOldRow) ResolveLandsDefault(
        int tier,
        bool cedhIntent,
        (int Row, bool IsApproximate) landRow,
        IReadOnlyList<string> commanderNames,
        IManabaseBaselineProvider? baseline,
        ICedhLandBaselineProvider? cedhBaseline)
    {
        if (tier == CommanderRuleset.CedhTierNumber
            && cedhIntent
            && cedhBaseline is not null
            && cedhBaseline.TryGetBaseline(commanderNames, out double mean, out _, out _, out _))
        {
            return ((int)Math.Round(mean), null);
        }

        ManabaseBracketBaseline? row = baseline?.TryGetBracketBaseline(landRow.Row);
        return row is null
            ? (FallbackLands, null)
            : ((int)Math.Round(row.AvgLands), landRow.IsApproximate ? landRow.Row : null);
    }
}
