using DeckFlow.Core.Analysis;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.Manabase;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>
/// Assigns each pool card to zero or more of Cut Lab's ten structural role keys using only the
/// existing role and deck-stat classifiers. This taxonomy is wider than <see cref="PlanRole"/>:
/// lands, ramp, and filler draw still matter for slot competition even though
/// <see cref="PlanRoleClassifier"/> deliberately excludes them from plan-presence roles, and Cut
/// Lab intentionally splits interaction more finely than the shared <see cref="PlanRole"/>
/// taxonomy. Multi-role membership is allowed; cutting a card reduces every role count it
/// currently fills.
/// </summary>
public static class CutLabRoleAssigner
{
    private static readonly string[] RoleKeys =
    [
        CutLabRoleKeys.Lands,
        CutLabRoleKeys.Ramp,
        CutLabRoleKeys.Draw,
        CutLabRoleKeys.InteractionTargeted,
        CutLabRoleKeys.InteractionMass,
        CutLabRoleKeys.Protection,
        CutLabRoleKeys.Engines,
        CutLabRoleKeys.Payoffs,
        CutLabRoleKeys.Wincons,
        CutLabRoleKeys.Tutor,
    ];

    // Shared primary-type order used both for UI grouping and deterministic service-side ranking.
    internal static readonly string[] TypeGroupOrder =
    [
        "Creature",
        "Planeswalker",
        "Battle",
        "Instant",
        "Sorcery",
        "Artifact",
        "Enchantment",
        "Land",
        "Other",
    ];

    internal static readonly IReadOnlyDictionary<string, string> RoleDisplayLabels =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["lands"] = "Lands",
            ["ramp"] = "Ramp",
            ["draw"] = "Card draw",
            ["tutor"] = "Tutors",
            ["interaction-targeted"] = "Targeted removal",
            ["interaction-mass"] = "Mass removal",
            ["protection"] = "Protection",
            ["engines"] = "Engines",
            ["payoffs"] = "Payoffs",
            ["wincons"] = "Win conditions",
        }.Concat(CutLabRoleKeys.FloorlessRegistry.Select(entry =>
            new KeyValuePair<string, string>(entry.Key, entry.Label)))
        .Append(new KeyValuePair<string, string>("other", "Other"))
        .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);

    /// <summary>Maps the Cut Lab play-experience string to the shared classifier mode.</summary>
    /// <param name="playExperience">User-selected play-experience key or label.</param>
    /// <returns>The matching mode, or <see cref="ManabaseMode.Casual"/> when unspecified or unknown.</returns>
    public static ManabaseMode ResolveMode(string? playExperience) => playExperience?.ToLowerInvariant() switch
    {
        "casual" => ManabaseMode.Casual,
        "focused" => ManabaseMode.Focused,
        "cedh" => ManabaseMode.Cedh,
        _ when string.Equals(playExperience, ManabaseLabels.Mode(ManabaseMode.Cedh), StringComparison.OrdinalIgnoreCase)
            => ManabaseMode.Cedh,
        _ when string.Equals(playExperience, ManabaseLabels.Mode(ManabaseMode.Focused), StringComparison.OrdinalIgnoreCase)
            => ManabaseMode.Focused,
        _ => ManabaseMode.Casual,
    };

    internal static string DisplayLabelFor(string roleKey)
        => RoleDisplayLabels.TryGetValue(roleKey, out string? label) ? label : roleKey;

    internal static IReadOnlyList<CutLabLockedOvershootGroupProjection> BuildLockedOvershootGroups(
        IReadOnlyList<CutLabLockedOvershootGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        return groups
            .Select(group => new CutLabLockedOvershootGroupProjection(
                DisplayLabelFor(group.RoleKey),
                group.CardNames))
            .ToArray();
    }

    /// <summary>
    /// Assigns the fixed-order Cut Lab role keys for a card.
    /// </summary>
    /// <param name="fact">Resolved card fact.</param>
    /// <param name="categories">Crowd-sourced category tags for the card.</param>
    /// <param name="mode">Classifier mode derived from play experience.</param>
    /// <param name="simFinalRoles">Whether to include Channel land removal in the hand-assigned roles.</param>
    /// <returns>The subset of role keys the card fills, in canonical order.</returns>
    public static IReadOnlyList<string> AssignRoles(
        CardFact fact,
        IReadOnlyList<string> categories,
        ManabaseMode mode,
        bool simFinalRoles = false)
    {
        ArgumentNullException.ThrowIfNull(fact);
        ArgumentNullException.ThrowIfNull(categories);

        string typeLine = fact.TypeLine;
        string oracle = fact.FrontOracleText;
        bool isLand = CutLabLockRules.IsLand(fact);
        // AssignRoles never uses combo membership; the builder grants wincons only through CutLabComboWinconPass.
        PlanRole roles = PlanRoleClassifier.Classify(fact, categories, isComboPiece: false, mode, out _);
        // Why: neutralize name and type so an Instant front alone cannot grant land interaction.
        // Read FrontOracleText so spell-front MDFCs like Fell the Profane keep the removal that LandFaceOracleText would drop.
        PlanRole oracleRoles = isLand
            ? PlanRoleClassifier.FromHeuristic(fact with { Name = string.Empty, TypeLine = "Land" }, mode)
            : PlanRole.None;

        List<string> assigned = new(RoleKeys.Length);

        if (isLand)
        {
            assigned.Add(CutLabRoleKeys.Lands);
        }

        // Why: DeckStatClassifier.IsRampCard first returns true for every type line containing
        // "Land", so without the gate every land would double-count as ramp and inflate downstream
        // role counts. Lands and ramp stay disjoint by construction.
        if (!isLand && DeckStatClassifier.IsRampCard(typeLine, oracle))
        {
            assigned.Add(CutLabRoleKeys.Ramp);
        }

        if (DeckStatClassifier.IsDrawCard(oracle))
        {
            assigned.Add(CutLabRoleKeys.Draw);
        }

        if (roles.HasFlag(PlanRole.TutorCombo))
        {
            assigned.Add(CutLabRoleKeys.Tutor);
        }

        // Why: targeted/mass are mutually exclusive; the !isMass gate makes that structural
        // rather than emergent, and also covers the category-tag path.
        bool isMass = DeckStatClassifier.IsBoardWipeCard(oracle) || (!isLand && HasWipeCategoryTag(categories));
        // Why: Casual drops pure counterspells from oracle roles; a crowd interaction tag
        // restores a land face only when its own oracle text actually counters a spell.
        if (!isMass
            && ((!isLand && IsTargetedRemovalOracle(oracle))
                || (!isLand && HasTargetedInteractionCategoryTag(categories))
                || (!isLand && PlanRoleClassifier.CountersASpell(oracle))
                || (isLand && PlanRoleClassifier.CountersASpell(oracle)
                    && PlanRoleClassifier.FromCategories(categories, mode).HasFlag(PlanRole.Interaction))
                || (isLand && (oracleRoles.HasFlag(PlanRole.Interaction)
                    || DeckStatClassifier.IsPseudoRemovalCard("Land", oracle)
                    || IsChannelLandRemoval(fact, simFinalRoles)))))
        {
            assigned.Add(CutLabRoleKeys.InteractionTargeted);
        }

        if (isMass)
        {
            assigned.Add(CutLabRoleKeys.InteractionMass);
        }

        if (DeckStatClassifier.IsProtectionCard(fact.Name, oracle))
        {
            assigned.Add(CutLabRoleKeys.Protection);
        }

        // Why: the shared PlanRoleClassifier keeps Engine on one-shot card advantage for the manabase
        // plan-presence lens (locked 2026-07-09), but Cut Lab's role display wants true repeatable
        // engines. Gate locally on permanent + repeatable draw, mirroring FromHeuristic's Engine rule,
        // so one-shot "draw two" spells tagged "card draw"/"value" no longer flood the engines role.
        if (roles.HasFlag(PlanRole.Engine)
            && !CardTypeLine.IsNonPermanentFront(typeLine)
            && DeckStatClassifier.IsDrawCard(oracle))
        {
            assigned.Add(CutLabRoleKeys.Engines);
        }

        if ((isLand ? oracleRoles : roles).HasFlag(PlanRole.Payoff))
        {
            assigned.Add(CutLabRoleKeys.Payoffs);
        }

        // Why: AssignRoles counts standalone finishers, including storm spells. The builder adds qualifying complete combos.
        if (DeckStatClassifier.IsClosingPowerCard(typeLine, oracle) || DeckStatClassifier.IsStormFinisher(oracle))
        {
            assigned.Add(CutLabRoleKeys.Wincons);
        }

        if (DeckStatClassifier.IsRecursionCard(oracle)
            || HasRecursionCategoryTag(categories))
        {
            assigned.Add(CutLabRoleKeys.Recursion);
        }

        if (categories.Contains(CutLabRoleKeys.Stax, StringComparer.OrdinalIgnoreCase)
            || DeckStatClassifier.IsStaxCard(fact.Name, oracle))
        {
            assigned.Add(CutLabRoleKeys.Stax);
        }

        if (assigned.Count == 0)
        {
            assigned.Add(CutLabRoleKeys.Residual);
        }

        return assigned;
    }

    private static bool HasRecursionCategoryTag(IReadOnlyList<string> categories)
    {
        return categories.Contains(CutLabRoleKeys.Recursion, StringComparer.OrdinalIgnoreCase);
    }

    private static bool HasWipeCategoryTag(IReadOnlyList<string> categories)
    {
        // Why: mirror PlanRoleClassifier.IsInteractionCategory's matching semantics for the
        // "wipe" needle locally so Cut Lab's targeted/mass split covers the category-tag path
        // without changing the shared lens.
        foreach (string category in categories)
        {
            if (category.ToLowerInvariant().Contains("wipe", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasTargetedInteractionCategoryTag(IReadOnlyList<string> categories)
    {
        foreach (string category in categories)
        {
            if (category.Contains("removal", StringComparison.OrdinalIgnoreCase)
                || category.Contains("interaction", StringComparison.OrdinalIgnoreCase)
                || category.Contains("answer", StringComparison.OrdinalIgnoreCase)
                || category.Contains("counterspell", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsChannelLandRemoval(CardFact fact, bool simFinalRoles) =>
        simFinalRoles && CutLabChannelLand.GetAbility(fact) is { } channel
        && (IsTargetedRemovalOracle(channel.Oracle) || HasTargetedDamageClause(channel.Oracle));

    private static bool IsTargetedRemovalOracle(string oracle)
    {
        bool hasNonSelfTarget = false;
        foreach (string clause in oracle.Split('.'))
        {
            if (clause.Contains("counter target", StringComparison.OrdinalIgnoreCase)
                || clause.Contains("counter that spell", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Why: Redirecting a targeted spell is interaction even when it does not counter or remove anything.
            if (clause.Contains("change the target of target spell", StringComparison.OrdinalIgnoreCase)
                || clause.Contains("new targets for target spell", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (clause.Contains("target", StringComparison.OrdinalIgnoreCase)
                && !clause.Contains("graveyard", StringComparison.OrdinalIgnoreCase)
                && !clause.Contains("you control", StringComparison.OrdinalIgnoreCase))
            {
                hasNonSelfTarget = true;

                if (clause.Contains("destroy", StringComparison.OrdinalIgnoreCase)
                    || clause.Contains("exile", StringComparison.OrdinalIgnoreCase)
                    || (clause.Contains("return target", StringComparison.OrdinalIgnoreCase)
                        && clause.Contains("hand", StringComparison.OrdinalIgnoreCase))
                    || (clause.Contains("target creature", StringComparison.OrdinalIgnoreCase)
                        && clause.Contains("gets -", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
        }

        return hasNonSelfTarget && oracle.Contains("exile that", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasTargetedDamageClause(string oracle) =>
        // Why: Damage identifies Channel land removal here while nonland damage keeps its existing roles.
        oracle.Split('.').Any(clause =>
            !clause.Contains("graveyard", StringComparison.OrdinalIgnoreCase)
            && !clause.Contains("you control", StringComparison.OrdinalIgnoreCase)
            && clause.Contains("deals ", StringComparison.OrdinalIgnoreCase)
            && clause.Contains(" damage to target ", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Groups locked cards that exceed a role target for Cut Lab overshoot guidance.</summary>
internal sealed record CutLabLockedOvershootGroupProjection(
    string RoleLabel,
    IReadOnlyList<string> CardNames);
