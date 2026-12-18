using DeckFlow.Core.Analysis;
using DeckFlow.Core.Commander;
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

    /// <summary>Resolves the tier and cEDH intent independently from the declared bracket and play experience.</summary>
    /// <param name="declaredBracket">The deck's declared tier, if present.</param>
    /// <param name="playExperience">The selected play experience, which can supply a fallback tier and cEDH intent.</param>
    /// <returns>The resolved tier, explicit cEDH intent, and whether a fallback label is needed.</returns>
    public static (int Tier, bool CedhIntent, bool WasFallback) ResolveBracket(int? declaredBracket, string playExperience)
    {
        ArgumentNullException.ThrowIfNull(playExperience);

        bool cedhIntent = string.Equals(playExperience, "cEDH", StringComparison.OrdinalIgnoreCase);
        if (declaredBracket is >= 1 and <= CommanderRuleset.CedhTierNumber)
        {
            return (declaredBracket.Value, cedhIntent, false);
        }

        int tier = playExperience switch
        {
            _ when cedhIntent => CommanderRuleset.CedhTierNumber,
            _ when string.Equals(playExperience, "Focused", StringComparison.OrdinalIgnoreCase) => 3,
            _ => 2,
        };
        return (tier, cedhIntent, true);
    }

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

        var (tier, cedhIntent, bracketWasFallback) = ResolveBracket(declaredBracket, playExperience);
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

            // Why: the bracket bands are prescriptive product opinion, while commander p25 is
            // descriptive of what people actually build; max() is the reconciliation. At brackets 4-5,
            // all 124 of 124 adopting payoffs commanders sit below the band, so a literal priority
            // chain would delete that guardrail outright. Both numbers stay visible because they answer
            // different questions.
            int effectiveDefault = Math.Max(bracketValue, commanderValue ?? 0);
            int planDelta = planDeltas[role];
            effectiveDefault = Math.Clamp(effectiveDefault + planDelta, 0, CutLabFloorRules.MaxFloor);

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

    /// <summary>Returns the default targeted-interaction floor for the mapped old-scale row.</summary>
    internal static int GetDefaultInteractionTargetedFloor(int oldBandRow)
    {
        return oldBandRow switch
        {
            2 => 4,
            3 => 5,
            4 => 7,
            _ => 9,
        };
    }

    internal static int GetDefaultInteractionMassFloor(int oldBandRow)
    {
        return oldBandRow switch
        {
            2 => 2,
            3 => 3,
            4 => 3,
            _ => 3,
        };
    }

    /// <summary>[ASSUMED] Unsigned product constants for non-lands, non-ramp, non-draw role floors.</summary>
    /// <remarks>User-adjustable via FLOOR-02; chosen during planning and awaiting product sign-off.</remarks>
    private static int GetBracketBand(string role, int oldBandRow)
    {
        return role switch
        {
            // Why: the split preserves the shipped interaction budget while biasing higher brackets toward targeted answers.
            "interaction-targeted" => GetDefaultInteractionTargetedFloor(oldBandRow),
            // Why: sweepers matter at every bracket, but the default demand flattens once decks optimize around narrower answers.
            "interaction-mass" => GetDefaultInteractionMassFloor(oldBandRow),
            // Why: tutors are user-configurable but have no default demand.
            "tutor" => 0,
            // Why: protection scales with combo pressure but stays below interaction because it is narrower.
            "protection" => oldBandRow switch { 2 => 2, 3 => 3, 4 => 4, _ => 5 },
            // Why: engine density rises through optimized play, then flattens because engines self-sustain.
            "engines" => oldBandRow switch { 2 => 4, 3 => 5, 4 => 6, _ => 6 },
            // Why: payoffs track engines so plans have enough closers without overloading dead finishers.
            "payoffs" => oldBandRow switch { 2 => 4, 3 => 5, 4 => 6, _ => 6 },
            // Why: most decks need only a small number of true wins even as optimization increases.
            "wincons" => oldBandRow switch { 2 => 2, 3 => 2, 4 => 3, _ => 3 },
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

/// <summary>Resolved floor payload for one Cut Lab role, including default provenance and user override state.</summary>
public sealed record CutLabResolvedFloor
{
    /// <summary>Stable serialized role key for this floor row.</summary>
    public string Role { get; init; } = string.Empty;

    /// <summary>Effective floor after merging the derived default with any user override.</summary>
    public int Floor { get; init; }

    /// <summary>True when the effective floor came from a user-set persisted override.</summary>
    public bool IsUserSet { get; init; }

    /// <summary>Freshly derived effective default before any user override merge; resets restore this max(bracket, commander) value.</summary>
    public int DefaultValue { get; init; }

    /// <summary>Bracket band before commander-aware max() resolution and before the plan delta is applied.</summary>
    public int BracketValue { get; init; }

    /// <summary>Freshly derived commander-specific floor when one matched; otherwise null.</summary>
    public int? CommanderValue { get; init; }

    /// <summary>Tier used to resolve the default values.</summary>
    public int ResolvedBracket { get; init; }

    /// <summary>Old-scale row used as an approximation for this floor, if any.</summary>
    public int? ApproximateOldRow { get; init; }

    /// <summary>True for tier 1 or a tier inferred from play experience.</summary>
    public bool BracketWasFallback { get; init; }

    /// <summary>Strategy-plan raise applied after bracket and commander default resolution.</summary>
    public int PlanDelta { get; init; }
}
