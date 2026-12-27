using System.Text.RegularExpressions;
using DeckFlow.Core.Analysis;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.CutLab;

/// <summary>
/// Assigns each pool card to Cut Lab roles using role and deck-stat classifiers and card-specific
/// exceptions. This taxonomy is wider than <see cref="PlanRole"/>:
/// lands, ramp, and filler draw still matter for slot competition even though
/// <see cref="PlanRoleClassifier"/> deliberately excludes them from plan-presence roles, and Cut
/// Lab intentionally splits interaction more finely than the shared <see cref="PlanRole"/>
/// taxonomy. Multi-role membership is allowed; cutting a card reduces every role count it
/// currently fills.
/// </summary>
public static partial class CutLabRoleAssigner
{
    // Keep exception placement consistent with the order of the rules in AssignRoles.
    private static readonly string[] RoleKeys =
    [
        CutLabRoleKeys.Lands,
        CutLabRoleKeys.Ramp,
        CutLabRoleKeys.Draw,
        CutLabRoleKeys.Tutor,
        CutLabRoleKeys.InteractionTargeted,
        CutLabRoleKeys.InteractionMass,
        CutLabRoleKeys.Protection,
        CutLabRoleKeys.Engines,
        CutLabRoleKeys.Payoffs,
        CutLabRoleKeys.Wincons,
        CutLabRoleKeys.Recursion,
        CutLabRoleKeys.Stax,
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
        PlanRole roles = PlanRoleClassifier.Classify(fact, categories, isComboPiece: false, mode, out _, out bool payoffMerit);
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
        // Why: Keep the legacy predicate so no card loses its role. The effect matcher only adds roles.
        if (!isMass
            && ((!isLand && IsTargetedRemovalOracle(oracle))
                || (!isLand && HasTargetedInteractionCategoryTag(categories))
                || (!isLand && PlanRoleClassifier.CountersASpell(oracle))
                || (!isLand && HasTargetedRemovalEffect(oracle))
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

        if (isLand ? oracleRoles.HasFlag(PlanRole.Payoff)
            : CutLabPayoffText.IsPayoff(typeLine, oracle, fact.Name)
                || roles.HasFlag(PlanRole.Payoff)
                || (CardTypeLine.IsNonPermanentFront(typeLine)
                    && HasSharedPayoff(typeLine, oracle, categories, mode, payoffMerit)))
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

        if (CutLabRoleExceptions.TryGet(fact.Name, out var exception))
        {
            assigned.RemoveAll(role => exception.Remove.Contains(role));
            assigned.AddRange(exception.Add.Except(assigned, StringComparer.Ordinal));
            assigned.Sort((left, right) => Array.IndexOf(RoleKeys, left).CompareTo(Array.IndexOf(RoleKeys, right)));
        }

        if (assigned.Count == 0)
        {
            assigned.Add(CutLabRoleKeys.Residual);
        }

        return assigned;
    }

    internal static bool IsAssignableExceptionRole(string? role)
        => role is not null && role != CutLabRoleKeys.Lands && RoleKeys.Contains(role);

    private static bool HasSharedPayoff(string typeLine, string oracle, IReadOnlyList<string> categories, ManabaseMode mode, bool payoffMerit)
    {
        string front = CutLabPayoffText.FrontFace(oracle);
        string payoffOracle = CutLabPayoffText.SharedSpellPayoffOracle(front);
        return (payoffMerit && ((payoffOracle == front
                    && (front == oracle || DeckStatClassifier.IsClosingPowerCard(typeLine, front)))
                || PlanRoleClassifier.FromCategories(categories, mode).HasFlag(PlanRole.Payoff)))
            || CutLabPayoffText.HasSharedSpellFinisherEvidence(payoffOracle);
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

    // Why: Channel abilities feed the simulation's final roles and were not re-measured with the effect matcher.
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

    private enum RemovalEffectKind
    {
        DestroyOrGainControl,
        Bounce,
        Damage,
        Exile,
        LinkedTheft,
        ToughnessReduction
    }

    private static bool HasTargetedRemovalEffect(string oracle)
    {
        if (!oracle.Contains("target ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (string clause in oracle.Split(['.', '\r', '\n', ';']))
        {
            // Anything before the colon is an activation cost.
            string effect = clause[(clause.LastIndexOf(':') + 1)..];
            foreach (Match verb in RemovalEffectPattern().Matches(effect))
            {
                GroupCollection groups = verb.Groups;
                if (groups["trigger"].Success)
                {
                    continue;
                }

                RemovalEffectKind kind = groups["bounce"].Success ? RemovalEffectKind.Bounce
                    : groups["damage"].Success ? RemovalEffectKind.Damage
                    : groups["exile"].Success ? RemovalEffectKind.Exile
                    : groups["untap"].Success ? RemovalEffectKind.LinkedTheft
                    : RemovalEffectKind.DestroyOrGainControl;
                if (HasAffectedPermanent(effect, verb.Index + verb.Length, kind))
                {
                    return true;
                }
            }

            if (!effect.Contains("/-", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Match start in EffectStartPattern().Matches(effect))
            {
                if (HasAffectedPermanent(effect, start.Index + start.Length, RemovalEffectKind.ToughnessReduction))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasAffectedPermanent(string effect, int start, RemovalEffectKind kind)
    {
        bool hasEligibleTarget = false;
        Match target = TargetPattern().Match(effect, start);
        // A fixed limit prevents rescanning arbitrarily long comma-separated target lists.
        for (int targets = 0; targets < 8 && target.Success; targets++)
        {
            string description = target.Groups["description"].Value;
            hasEligibleTarget |= !target.Groups["self"].Success
                && !target.Groups["zone"].Success
                && (kind switch
                {
                    RemovalEffectKind.Damage => CreatureRecipientPattern().IsMatch(description),
                    RemovalEffectKind.Bounce => !NonPermanentBounceTargetPattern().IsMatch(description),
                    RemovalEffectKind.Exile => SpellTargetPattern().IsMatch(description) || !NonPermanentPattern().IsMatch(description),
                    _ => !NonPermanentPattern().IsMatch(description)
                });

            int end = target.Index + target.Length;
            Match next = NextTargetPattern().Match(effect, end);
            if (!next.Success && kind == RemovalEffectKind.Damage)
            {
                next = NextDamageRecipientPattern().Match(effect, end);
            }

            if (!next.Success)
            {
                return hasEligibleTarget
                    && (kind switch
                    {
                        RemovalEffectKind.Bounce => HandDestinationPattern().IsMatch(effect, end),
                        RemovalEffectKind.ToughnessReduction => ToughnessReductionPattern().IsMatch(effect, end),
                        RemovalEffectKind.LinkedTheft => LinkedTheftPattern().IsMatch(effect, end),
                        _ => true
                    });
            }

            target = TargetPattern().Match(effect, next.Index + next.Length);
        }

        return false;
    }

    private const RegexOptions OracleRegexOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string EffectStart = @"(?:^|[,•—])\s*(?:(?:and|then) )?(?:you (?:may )?)?";
    private const string TargetCount = @"(?:one|two|three|four|five|X)";
    private const string TargetLead = @"(?:each of )?(?:(?:up to )?" + TargetCount + @" |any number of )?(?:other |another )?";
    private const string DamageRecipientLead = @"(?:to |divided as you choose among (?:" + TargetCount
        + @", (?:" + TargetCount + @", )*or )?)" + TargetLead;
    private const string DamageAmount = @"(?:(?!\b(?:damage|deals?)\b)[^,;:]){0,80}\bdamage";

    [GeneratedRegex(@"(?<trigger>\b(?:when|whenever)\b[^,]*)|" + EffectStart
        + @"(?:destroy |(?<exile>exile )|(?<bounce>return )|gain control of |(?<untap>untap ))"
        + TargetLead + @"(?=target )|\b(?:deals|(?:have it|each) deal) (?<damage>" + DamageAmount
        + @"(?: equal to (?:(?!\bdeals?\b)[^,;:]){1,120}?)? " + DamageRecipientLead + @")(?=target )", OracleRegexOptions)]
    private static partial Regex RemovalEffectPattern();

    [GeneratedRegex(EffectStart + TargetLead + @"(?=target )", OracleRegexOptions)]
    private static partial Regex EffectStartPattern();

    // Read only the target description and its qualifiers. Later effects and destinations stay outside it.
    private const string TargetWord = @"(?!(?:an|a|another|you|your|they|to|from|in|on|with|without|for|until|if|unless|that|when|where|gets?|gains?|loses?|deals?|is|has|becomes|then|target)\b|defending player controls\b|and\b(?!/)|or (?:another )?target\b)[\w/'’-]+";

    [GeneratedRegex(@"\Gtarget (?<description>" + TargetWord + @"(?:(?: |, (?!target ))" + TargetWord + @")*)"
        + @"(?: with " + TargetWord + @"(?: " + TargetWord + @")*)?"
        + @"(?: (?<self>you control)\b| you don't control\b| (?:(?:an|a) opponent|that player|defending player) controls\b)?"
        + @"(?: (?:from|in) (?<zone>(?:(?:your|their|a|any|that player's|an opponent's|its owner's) )?(?:graveyard|hand|library|exile))\b)?", OracleRegexOptions)]
    private static partial Regex TargetPattern();

    [GeneratedRegex(@"\G(?:, ?(?:and |or )?| +(?:and|or) )" + TargetLead + @"(?=target )", OracleRegexOptions)]
    private static partial Regex NextTargetPattern();

    [GeneratedRegex(@"^spells?$", OracleRegexOptions)]
    private static partial Regex SpellTargetPattern();

    [GeneratedRegex(@"\bspells?\b|" + NonPermanentBounceTarget, OracleRegexOptions)]
    private static partial Regex NonPermanentPattern();

    // Returning a spell to hand is existing stack interaction.
    private const string NonPermanentBounceTarget = @"\b(?:player|opponent|card|ability|emblem)s?\b";

    [GeneratedRegex(NonPermanentBounceTarget, OracleRegexOptions)]
    private static partial Regex NonPermanentBounceTargetPattern();

    [GeneratedRegex(@"\G(?:, (?:and )?| and )" + DamageAmount + @" " + DamageRecipientLead + @"(?=target )", OracleRegexOptions)]
    private static partial Regex NextDamageRecipientPattern();

    [GeneratedRegex(@"\bcreatures?\b(?!['’]| (?:cards?|spells?)\b)", OracleRegexOptions)]
    private static partial Regex CreatureRecipientPattern();

    [GeneratedRegex(@"\G *to [^,]+?\bhands?\b", OracleRegexOptions)]
    private static partial Regex HandDestinationPattern();

    [GeneratedRegex(@"\G *gets? -(?:[0-9]+|X)/-(?:[1-9][0-9]*|X)\b", OracleRegexOptions)]
    private static partial Regex ToughnessReductionPattern();

    [GeneratedRegex(@"\G and (?:you may )?gain control of it\b", OracleRegexOptions)]
    private static partial Regex LinkedTheftPattern();

    private static bool HasTargetedDamageClause(string oracle) =>
        // Why: This helper serves Channel lands only. The effect matcher handles nonland damage.
        oracle.Split('.').Any(clause =>
            !clause.Contains("graveyard", StringComparison.OrdinalIgnoreCase)
            && !clause.Contains("you control", StringComparison.OrdinalIgnoreCase)
            && clause.Contains("deals ", StringComparison.OrdinalIgnoreCase)
            && clause.Contains(" damage to target ", StringComparison.OrdinalIgnoreCase));
}
