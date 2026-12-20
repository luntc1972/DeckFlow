using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Input card shape for the pure Cut Lab round engine.</summary>
/// <param name="Name">Display card name.</param>
/// <param name="Quantity">Quantity in the derived working list.</param>
/// <param name="TypeLine">Resolved type line for the card.</param>
/// <param name="IsCommander"><see langword="true"/> when this card is the deck's commander.</param>
/// <param name="IsLocked"><see langword="true"/> when this card is protected from cuts.</param>
/// <param name="ManaValue">Mana value used for deterministic fallback ordering.</param>
/// <param name="IsLand"><see langword="true"/> when the card is a land.</param>
/// <param name="Roles">Assigned structural role keys for the card.</param>
/// <param name="Categories">Assigned category tags for the card.</param>
public sealed record CutLabRoundInputCard(
    string Name,
    int Quantity,
    string TypeLine,
    bool IsCommander,
    bool IsLocked,
    double ManaValue,
    bool IsLand,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Categories);

/// <summary>One ordered proposal candidate emitted by the round engine.</summary>
/// <param name="CardName">Display card name to propose next.</param>
/// <param name="RoundKey">Stable round key for restore and decision logging.</param>
/// <param name="RoundLabel">Fixed UI banner copy for the round.</param>
/// <param name="FindingCount">Number of discriminating findings attached to this card.</param>
/// <param name="DiscriminatingFindingKinds">Distinct discriminating finding kinds used for evidence chips.</param>
/// <param name="CheckedCommanderThemesAvailable">Whether checked commander theme data was available for round copy.</param>
/// <param name="PlanSignalAvailable">Whether plan affinity can distinguish non-infrastructure cards. The default true selects the sentence mentioning off-plan and preserves compilation for callers that omit this argument.</param>
public sealed record CutLabRoundQueueItem(
    string CardName,
    string RoundKey,
    string RoundLabel,
    int FindingCount,
    IReadOnlyList<CutLabFindingKind> DiscriminatingFindingKinds,
    bool CheckedCommanderThemesAvailable = false,
    bool PlanSignalAvailable = true)
{
    /// <summary>Card-specific reason it was classified in the infrastructure round, if available.</summary>
    public string? InfrastructureReason { get; init; }

    /// <summary>Server-authored evidence sentence for this proposal.</summary>
    public string FindingSummary => RoundKey switch
    {
        CutLabCutRoundEngine.InfrastructureKey => InfrastructureReason ?? "Consider mana base and staples after other cut candidates.",
        _ when FindingCount > 0 => $"Flagged by {FindingCount} finding kind(s):",
        CutLabCutRoundEngine.Round2Key when !CheckedCommanderThemesAvailable && PlanSignalAvailable =>
            "No structural finding flags this card, but it is off your plan.",
        _ => "No structural finding flags this card — it's a preference call.",
    };
}

/// <summary>Deterministic ordered plan for the current cut rounds.</summary>
public sealed record CutLabRoundPlan
{
    /// <summary>Ordered proposal queue across the active rounds and second-pass loop.</summary>
    public required IReadOnlyList<CutLabRoundQueueItem> Queue { get; init; }

    /// <summary>The next single proposal to present, or <see langword="null"/> when already at target.</summary>
    public CutLabRoundQueueItem? NextProposal { get; init; }

    /// <summary>Whether checked commander theme data was available for round copy.</summary>
    public bool CheckedCommanderThemesAvailable { get; init; }

    /// <summary>Cards still needing to be cut to reach 100, clamped at zero.</summary>
    public required int CardsRemainingToTarget { get; init; }

    /// <summary>Read-only advisory list for locked-card overshoot states, when applicable.</summary>
    public CutLabLockedOvershootAdvisory? LockedOvershootAdvisory { get; init; }
}

/// <summary>One grouped role bucket inside the locked-overshoot advisory.</summary>
public sealed record CutLabLockedOvershootGroup(
    string RoleKey,
    IReadOnlyList<string> CardNames);

/// <summary>Read-only suggestion list for locked-card overshoot states.</summary>
public sealed record CutLabLockedOvershootAdvisory(
    int CardsOverTarget,
    int HiddenCount,
    IReadOnlyList<CutLabLockedOvershootGroup> Groups);

/// <summary>Builds Cut Lab's fixed-order cut proposal sequence from the derived working list.</summary>
public static class CutLabCutRoundEngine
{
    internal const int TargetDeckSize = 100;

    /// <summary>Stable round key for obvious-cut proposals.</summary>
    public const string Round1Key = "round-1";

    /// <summary>Stable round key for structural-choice proposals.</summary>
    public const string Round2Key = "round-2";

    /// <summary>Stable round key for preference-call proposals.</summary>
    public const string Round3Key = "round-3";

    /// <summary>Stable round key for mana-base and staple proposals.</summary>
    public const string InfrastructureKey = "infrastructure";

    /// <summary>Stable round key for revisiting deferred cards.</summary>
    public const string SecondPassDeferredKey = "second-pass-deferred";

    /// <summary>Stable round key for revisiting earlier rejected cards.</summary>
    public const string SecondPassRejectedKey = "second-pass-rejected";

    /// <summary>Stable round key for committed what-if swaps.</summary>
    public const string WhatifSwapKey = "whatif-swap";

    /// <summary>Fixed UI banner copy for round 1.</summary>
    public const string Round1Label = "Round 1 · Off-theme cuts";

    /// <summary>Round 1 label when checked commander themes are unavailable.</summary>
    public const string Round1FallbackLabel = "Round 1 · Structural cuts";

    /// <summary>Fixed UI banner copy for round 2.</summary>
    public const string Round2Label = "Round 2 · Structural choices";

    /// <summary>Fixed UI banner copy for round 3.</summary>
    public const string Round3Label = "Round 3 · Preference calls";

    /// <summary>Fixed UI banner copy for infrastructure proposals.</summary>
    public const string InfrastructureLabel = "Round 4 · Mana base & staples";

    /// <summary>Fixed UI banner copy for the deferred second pass.</summary>
    public const string SecondPassDeferredLabel = "Second pass · Revisiting deferred cards";

    /// <summary>Fixed UI banner copy for the rejected second pass.</summary>
    public const string SecondPassRejectedLabel = "Second pass · Revisiting earlier decisions";

    /// <summary>Fixed UI banner copy for committed what-if swaps.</summary>
    public const string WhatifSwapLabel = "What-if swap";

    // Why: "Obvious cuts" should reflect findings that discriminate among cards.
    // Only StrandedSubtheme supplies a counted per-card
    // structural reason; an allow-list keeps future finding kinds from counting by default.
    // CurveCongestion informs curve assessment without promoting cards up the cut queue.
    // WeakFloorCase and RedundantFinishers are role-wide warnings that attach to every member of
    // a protected or redundant role uniformly, so they rank nothing against anything.
    // ComboProtected and EnablerStarved are combo advisories, and both are emitted from the same
    // near-combo input (CutLabStructuralFindings.Compute feeds `nearCombos` to both detectors under
    // the same threshold). Counting only one of the pair meant a card was pushed *toward* being cut
    // for being a combo piece: the protective finding scored 0 while its punitive twin scored +1,
    // so combo-dense cards sorted to the top of round 1. Combo findings inform the user; they never
    // promote a card up the cut queue. Both still render in the UI.
    // StrandedOffPlanPackage is a role-wide warning that attaches uniformly to every card in an
    // off-plan package. The plan-affinity rank already carries the per-card signal, so this finding ranks
    // nothing against anything.
    // FunctionalTwins is excluded because its evidence is supplemental and must not affect tally-based
    // queue assignment; it remains available for direct finding display.
    private static readonly IReadOnlySet<CutLabFindingKind> CountedFindingKinds =
        new HashSet<CutLabFindingKind>
        {
            CutLabFindingKind.StrandedSubtheme,
        };

    private static readonly IReadOnlySet<string> InteractionRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "interaction-targeted",
        "interaction-mass",
        "protection",
    };

    private static readonly IReadOnlySet<string> OffThemeRolePlayerRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        CutLabRoleKeys.Tutor,
        CutLabRoleKeys.Protection,
        CutLabRoleKeys.InteractionTargeted,
        CutLabRoleKeys.InteractionMass,
        CutLabRoleKeys.Draw,
    };

    // Why: headroom (in-pool count minus effective floor) is now the primary locked-overshoot rank, because
    // the old fixed order put wincons first as least-structural even though wincons usually has the least
    // slack against its floor. This array survives as the deterministic tiebreak so the advisory still stays
    // stable between rounds even if the canonical floor order changes. Within the interaction split, mass
    // ranks before targeted because sweepers are more replaceable overshoot cuts than cheap point answers.
    private static readonly string[] LockedOvershootRoleOrder =
    [
        "wincons",
        "payoffs",
        "engines",
        "tutor",
        "protection",
        "interaction-mass",
        "interaction-targeted",
        "draw",
        "ramp",
        "lands",
        "other",
    ];

    /// <summary>Returns the fixed round label for a stable round key.</summary>
    /// <param name="roundKey">Stable round key.</param>
    /// <returns>The fixed label for known rounds, or the original key when unknown.</returns>
    /// <param name="checkedCommanderThemesAvailable">Whether checked commander theme data is available.</param>
    public static string LabelFor(string roundKey, bool checkedCommanderThemesAvailable = false)
        => roundKey switch
        {
            Round1Key => checkedCommanderThemesAvailable ? Round1Label : Round1FallbackLabel,
            Round2Key => Round2Label,
            Round3Key => Round3Label,
            InfrastructureKey => InfrastructureLabel,
            SecondPassDeferredKey => SecondPassDeferredLabel,
            SecondPassRejectedKey => SecondPassRejectedLabel,
            WhatifSwapKey => WhatifSwapLabel,
            _ => roundKey,
        };

    /// <summary>Returns the fixed round label for a decision, falling back to the current plan mode for older decisions.</summary>
    /// <param name="decision">Decision whose round label is needed.</param>
    /// <param name="fallbackCheckedCommanderThemesAvailable">Current plan mode used when the decision has no stored mode.</param>
    /// <returns>The round label for the decision.</returns>
    public static string LabelFor(CutLabDecision decision, bool fallbackCheckedCommanderThemesAvailable)
        => LabelFor(decision.Round, decision.CheckedCommanderThemesAvailable ?? fallbackCheckedCommanderThemesAvailable);

    /// <summary>Returns the fixed banner body copy for a stable round key.</summary>
    /// <param name="roundKey">Stable round key.</param>
    /// <returns>The supporting banner copy for known rounds, or empty when unknown.</returns>
    /// <param name="checkedCommanderThemesAvailable">Whether checked commander theme data is available.</param>
    /// <param name="planSignalAvailable">Whether plan affinity can distinguish non-infrastructure cards. The default true selects the sentence mentioning off-plan and preserves compilation for callers that omit this argument.</param>
    public static string RoundBannerBodyFor(string roundKey, bool checkedCommanderThemesAvailable = false, bool planSignalAvailable = true)
        => roundKey switch
        {
            Round1Key => checkedCommanderThemesAvailable
                ? "Off-theme cuts — cards outside your deck's themes."
                : "Cards in a stranded subtheme that are also off your plan.",
            Round2Key => checkedCommanderThemesAvailable
                ? "On-theme cards in a stranded subtheme."
                : planSignalAvailable
                    ? "Cards with one reason to cut: a stranded subtheme, or off your plan."
                    : "Cards in a stranded subtheme.",
            Round3Key => "Everything else, ordered by smallest measurable tradeoff first.",
            InfrastructureKey => "Mana base & staples — proposed only after everything else.",
            SecondPassDeferredKey => "Still over 100 cards. These were deferred earlier; take another look.",
            SecondPassRejectedKey => "Still over 100 cards. These were deferred or kept earlier; take another look.",
            WhatifSwapKey => "A hypothetical swap you kept.",
            _ => string.Empty,
        };

    /// <summary>Returns whether the provided value is one of Cut Lab's stable round keys.</summary>
    /// <param name="roundKey">Candidate round key.</param>
    /// <returns><see langword="true"/> when the key is a known round key.</returns>
    public static bool IsKnownRoundKey(string? roundKey)
        => roundKey is Round1Key
            or Round2Key
            or Round3Key
            or InfrastructureKey
            or SecondPassDeferredKey
            or SecondPassRejectedKey
            or WhatifSwapKey;

    /// <summary>Builds the deterministic ordered proposal queue for the current working list.</summary>
    /// <param name="workingList">Derived working-list cards for the current session state.</param>
    /// <param name="findings">Structural findings already computed for the current working list.</param>
    /// <param name="decisions">Current decision history for second-pass routing and defensive accepted-card filtering.</param>
    /// <param name="cardsToCutTarget">Cards still needing to be cut to reach 100.</param>
    /// <param name="round3DeltaMagnitudes">Optional pure ordering hint for round 3 tradeoff magnitude.</param>
    /// <param name="floorByRole">Optional effective role floors used to rank the locked-overshoot advisory by headroom.</param>
    /// <param name="roleCounts">Optional in-pool role counts used to rank the locked-overshoot advisory by headroom.</param>
    /// <param name="planAffinities">Optional plan affinity keyed by normalized card name.</param>
    /// <param name="checkedCommanderThemesAvailable">Whether checked commander theme data was available.</param>
    /// <param name="stapleCardNames">Optional normalized staple card names for infrastructure routing.</param>
    /// <returns>The ordered queue, top proposal, and cards still remaining to target.</returns>
    public static CutLabRoundPlan BuildQueue(
        IReadOnlyList<CutLabRoundInputCard> workingList,
        CutLabStructuralFindingsResult findings,
        IReadOnlyList<CutLabDecision> decisions,
        int cardsToCutTarget,
        IReadOnlyDictionary<string, double>? round3DeltaMagnitudes = null,
        IReadOnlyDictionary<string, int>? floorByRole = null,
        IReadOnlyDictionary<string, int>? roleCounts = null,
        IReadOnlyDictionary<string, CutLabPlanAffinity>? planAffinities = null,
        bool checkedCommanderThemesAvailable = false,
        IReadOnlySet<string>? stapleCardNames = null)
    {
        ArgumentNullException.ThrowIfNull(workingList);
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(decisions);

        int cardsRemainingToTarget = Math.Max(cardsToCutTarget, 0);
        if (cardsRemainingToTarget == 0)
        {
            return new CutLabRoundPlan
            {
                Queue = [],
                NextProposal = null,
                CardsRemainingToTarget = 0,
                CheckedCommanderThemesAvailable = checkedCommanderThemesAvailable,
                LockedOvershootAdvisory = null,
            };
        }

        IReadOnlyDictionary<string, CutLabDecision> latestDecisions = CutLabWorkingList.LatestDecisionsByCard(decisions);
        IReadOnlySet<string> acceptedCardNames = latestDecisions
            .Where(entry => entry.Value.Kind == CutLabDecisionKind.Accepted)
            .Select(entry => entry.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Why: ComboProtected is deliberately absent from the tally so it can never promote a card,
        // but that left it with no effect whatsoever — a card sitting in two complete combos could
        // still lead a round on one unrelated finding. Complete combo pieces that would land in
        // Round 1 are routed to Round 3. Combo membership is also the FIRST
        // ordering key of rounds 1–3, so a combo piece is proposed only after equally-flagged
        // non-combo cards in that same round. In second-pass rounds, combo demotion is a
        // FIRST-APPEARANCE-ONLY rule: cards that have not yet been revisited sort before cards
        // re-decided in that pass, while revisited cards rotate purely by ordinal. This prevents
        // starvation where a re-deferred ordinary card permanently outranks an
        // older combo piece.
        // Why: only CompletePiece evidence counts toward demotion. A NeedsPartner combo piece is
        // missing its partner and is already a cut candidate (the same card EnablerStarved flags);
        // demoting it a second time for the same reason is backwards.
        // Why: only the combo demotion set is normalized through CutLabCardNames.Normalize/.Comparer,
        // so a DFC card whose deck-side full name ("Front // Back") differs from the Spellbook-side
        // front-face name still matches. General finding tallies deliberately retain their raw
        // OrdinalIgnoreCase keys; that is currently safe because ComboProtected is excluded from
        // those tallies, and changing their keying would alter round 1–3 assignment for every deck.
        IReadOnlySet<string> comboProtectedCardNames = findings.Findings
            .Where(finding => finding.Kind == CutLabFindingKind.ComboProtected)
            .SelectMany(finding => finding.Evidence)
            .Where(evidence => evidence.BadgeState == ComboBadgeState.CompletePiece)
            .Select(evidence => evidence.CardName)
            .Where(cardName => !string.IsNullOrWhiteSpace(cardName))
            .Select(CutLabCardNames.Normalize)
            .ToHashSet(CutLabCardNames.Comparer);
        IReadOnlyDictionary<string, CardFindingTally> findingTallies = BuildFindingTallies(findings.Findings);

        IReadOnlyList<CutLabRoundInputCard> eligibleCards = workingList
            .Where(card =>
                !card.IsLocked
                && !card.IsCommander
                && !acceptedCardNames.Contains(card.Name)
                && (!latestDecisions.TryGetValue(card.Name, out CutLabDecision? decision) || decision.Kind != CutLabDecisionKind.Rejected)
                // Why: the current decision model cuts whole working-list entries, never partial quantities.
                && card.Quantity <= cardsRemainingToTarget)
            .ToArray();
        bool[] remainderReachability = BuildRemainderReachability(eligibleCards, cardsRemainingToTarget);
        IReadOnlyList<CutLabRoundInputCard> remainderSafeCards = eligibleCards
            .Where((card, index) => remainderReachability[index])
            .ToArray();
        IReadOnlyList<CutLabRoundInputCard> queueEligibleCards = remainderSafeCards.Count > 0
            ? remainderSafeCards
            : eligibleCards;

        IReadOnlyList<(CutLabRoundInputCard Card, CardFindingTally Tally)> firstPassCards = queueEligibleCards
            .Where(card => !latestDecisions.TryGetValue(card.Name, out CutLabDecision? latestDecision) || latestDecision.Kind == CutLabDecisionKind.Accepted)
            .Select(card => (card, TallyFor(findingTallies, card.Name)))
            .ToArray();

        bool planSignalAvailable = planAffinities is not null
            && workingList.Any(card => InfrastructureReasonFor(card, stapleCardNames) is null
                && CutLabPlanAffinityResolver.For(planAffinities, card.Name).IsOnPlan);

        IReadOnlyList<FirstPassCard> classifiedCards = firstPassCards
            .Select(entry => ClassifyFirstPassCard(entry.Card, entry.Tally, planAffinities, checkedCommanderThemesAvailable, stapleCardNames, planSignalAvailable, floorByRole, roleCounts, comboProtectedCardNames))
            .ToArray();

        ILookup<string, FirstPassCard> cardsByRound = classifiedCards.ToLookup(card => card.RoundKey);
        IEnumerable<CutLabRoundQueueItem> firstPass = new[] { Round1Key, Round2Key, Round3Key, InfrastructureKey }
            .SelectMany(key => OrderQueue(cardsByRound[key], key, comboProtectedCardNames, round3DeltaMagnitudes, checkedCommanderThemesAvailable, planSignalAvailable));

        IReadOnlyList<CutLabRoundQueueItem> SecondPass(CutLabDecisionKind kind, string key)
            => queueEligibleCards
                .Where(card => latestDecisions.TryGetValue(card.Name, out CutLabDecision? decision) && decision.Kind == kind)
                .Select(card => (Card: card, Tally: TallyFor(findingTallies, card.Name), Decision: latestDecisions[card.Name]))
                .OrderBy(entry => IsSecondPassRound(entry.Decision.Round) ? 1 : 0)
                .ThenBy(entry => IsSecondPassRound(entry.Decision.Round) ? 0 : ComboProtectionRank(comboProtectedCardNames, entry.Card.Name))
                .ThenBy(entry => entry.Decision.Ordinal)
                .ThenBy(entry => entry.Card.Name, StringComparer.OrdinalIgnoreCase)
                .Select(entry => ToQueueItem(entry.Card.Name, key, entry.Tally, checkedCommanderThemesAvailable, planSignalAvailable))
                .ToArray();

        IReadOnlyList<CutLabRoundQueueItem> deferredPass = SecondPass(CutLabDecisionKind.Deferred, SecondPassDeferredKey);

        IReadOnlyList<CutLabRoundQueueItem> queue = firstPass
            .Concat(deferredPass)
            .ToArray();
        CutLabLockedOvershootAdvisory? lockedOvershootAdvisory = BuildLockedOvershootAdvisory(workingList, floorByRole, roleCounts);

        return new CutLabRoundPlan
        {
            Queue = queue,
            NextProposal = queue.FirstOrDefault(),
            CardsRemainingToTarget = cardsRemainingToTarget,
            CheckedCommanderThemesAvailable = checkedCommanderThemesAvailable,
            LockedOvershootAdvisory = lockedOvershootAdvisory,
        };
    }

    internal static IReadOnlyList<CutLabRoundInputCard> BuildInputs(
        IReadOnlyList<CutLabPoolCard> workingList,
        IReadOnlyList<CutLabAnalyzedCard> analyzedCards)
    {
        IReadOnlyDictionary<string, CutLabAnalyzedCard> analyzedByName = CutLabCardNames.ToLastWinsDictionary(
            analyzedCards,
            card => card.Name);

        return workingList
            .Select(card =>
            {
                analyzedByName.TryGetValue(CutLabCardNames.Normalize(card.Name), out CutLabAnalyzedCard? analyzedCard);
                return new CutLabRoundInputCard(
                    card.Name,
                    card.Quantity,
                    card.TypeLine,
                    card.IsCommander,
                    card.IsLocked,
                    analyzedCard?.ManaValue ?? 0,
                    analyzedCard?.IsLand ?? false,
                    analyzedCard?.Roles ?? [],
                    analyzedCard?.Categories ?? []);
            })
            .ToArray();
    }

    /// <summary>Builds structural findings and the corresponding deterministic round plan.</summary>
    /// <param name="workingList">Derived working-list cards for the current session state.</param>
    /// <param name="context">Resolved analysis context for the working list.</param>
    /// <param name="floorByRole">Effective role floors for structural analysis.</param>
    /// <param name="decisions">Current decision history.</param>
    /// <param name="twinsEnabled"><c>true</c> when the <c>analysis.cut-lab.functional-twins</c> flag is on for this request.</param>
    /// <param name="round3DeltaMagnitudes">Optional pure ordering hint for round 3 tradeoff magnitude.</param>
    /// <param name="planAffinities">Optional plan affinity keyed by normalized card name.</param>
    /// <param name="checkedCommanderThemesAvailable">Whether checked commander theme data was available.</param>
    /// <param name="provenEquivalenceEnabled">Proven-equivalence flag value captured for this request.</param>
    /// <returns>The structural findings and the corresponding round plan.</returns>
    internal static (CutLabStructuralFindingsResult Findings, CutLabRoundPlan RoundPlan) BuildFindingsAndRoundPlan(
        IReadOnlyList<CutLabPoolCard> workingList,
        CutLabAnalysisContext context,
        IReadOnlyDictionary<string, int> floorByRole,
        IReadOnlyList<CutLabDecision> decisions,
        bool twinsEnabled,
        IReadOnlyDictionary<string, double>? round3DeltaMagnitudes = null,
        IReadOnlyDictionary<string, CutLabPlanAffinity>? planAffinities = null,
        bool checkedCommanderThemesAvailable = false,
        bool provenEquivalenceEnabled = false)
    {
        ArgumentNullException.ThrowIfNull(workingList);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(floorByRole);
        ArgumentNullException.ThrowIfNull(decisions);

        CutLabStructuralFindingsResult findings = CutLabStructuralFindings.Compute(
            context.AnalyzedCards,
            context.Classification.AlmostIncludedCombos,
            floorByRole,
            context.Classification.ComboDataAvailable,
            context.Classification.CategoryDataAvailable,
            completeCombos: context.Classification.CardComboMembership.Values
                .SelectMany(membership => membership.CompleteCombos)
                .Distinct()
                .ToArray(),
            twinsEnabled: twinsEnabled,
            planAffinities: planAffinities,
            provenEquivalenceEnabled: provenEquivalenceEnabled);
        CutLabRoundPlan roundPlan = BuildQueue(
            BuildInputs(workingList, context.AnalyzedCards),
            findings,
            decisions,
            workingList.Sum(card => card.Quantity) - TargetDeckSize,
            round3DeltaMagnitudes,
            floorByRole,
            context.RoleCounts,
            planAffinities,
            checkedCommanderThemesAvailable,
            context.Classification.StapleCardNames);
        return (findings, roundPlan);
    }

    private static bool[] BuildRemainderReachability(IReadOnlyList<CutLabRoundInputCard> cards, int target)
    {
        // Why: Preserve the original exception behavior for invalid negative inputs.
        if (target < 0 || cards.Any(card => card.Quantity < 0))
        {
            return cards.Select((card, index) => IsRemainderReachable(cards, index, target)).ToArray();
        }

        if (cards.Count == 0)
        {
            return [];
        }

        bool[][] prefixes = new bool[cards.Count + 1][];
        prefixes[0] = new bool[target + 1];
        prefixes[0][0] = true;
        for (int index = 0; index < cards.Count; index++)
        {
            prefixes[index + 1] = (bool[])prefixes[index].Clone();
            AddQuantity(prefixes[index + 1], cards[index].Quantity);
        }

        bool[] suffix = new bool[target + 1];
        suffix[0] = true;
        bool[] result = new bool[cards.Count];
        for (int index = cards.Count - 1; index >= 0; index--)
        {
            int remainder = target - cards[index].Quantity;
            for (int sum = 0; sum <= remainder; sum++)
            {
                if (prefixes[index][sum] && suffix[remainder - sum])
                {
                    result[index] = true;
                    break;
                }
            }

            AddQuantity(suffix, cards[index].Quantity);
        }

        return result;

        static void AddQuantity(bool[] reachable, int quantity)
        {
            for (int sum = reachable.Length - 1; sum >= quantity; sum--)
            {
                reachable[sum] |= reachable[sum - quantity];
            }
        }
    }

    private static bool IsRemainderReachable(
        IReadOnlyList<CutLabRoundInputCard> eligibleCards,
        int excludedIndex,
        int target)
    {
        int remainder = target - eligibleCards[excludedIndex].Quantity;
        if (remainder < 0)
        {
            return false;
        }

        bool[] reachable = new bool[remainder + 1];
        reachable[0] = true;
        for (int index = 0; index < eligibleCards.Count; index++)
        {
            if (index == excludedIndex)
            {
                continue;
            }

            int quantity = eligibleCards[index].Quantity;
            for (int sum = remainder; sum >= quantity; sum--)
            {
                reachable[sum] |= reachable[sum - quantity];
            }
        }

        return reachable[remainder];
    }

    private static IReadOnlyDictionary<string, CardFindingTally> BuildFindingTallies(
        IReadOnlyList<CutLabFinding> findings)
    {
        Dictionary<string, HashSet<CutLabFindingKind>> tallies = new(StringComparer.OrdinalIgnoreCase);

        foreach (CutLabFinding finding in findings)
        {
            if (!CountedFindingKinds.Contains(finding.Kind))
            {
                continue;
            }

            HashSet<string> cardNamesInFinding = finding.Evidence
                .Select(evidence => evidence.CardName)
                .Where(cardName => !string.IsNullOrWhiteSpace(cardName))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (string cardName in cardNamesInFinding)
            {
                if (!tallies.TryGetValue(cardName, out HashSet<CutLabFindingKind>? tally))
                {
                    tally = [];
                    tallies[cardName] = tally;
                }

                tally.Add(finding.Kind);
            }
        }

        return tallies.ToDictionary(
            entry => entry.Key,
            entry => new CardFindingTally(
                entry.Value.OrderBy(kind => kind.ToString(), StringComparer.Ordinal).ToArray()),
            StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsFloorHeld(
        IReadOnlyList<string> roles,
        IReadOnlyDictionary<string, int>? floorByRole,
        IReadOnlyDictionary<string, int>? roleCounts)
        => floorByRole is not null && roleCounts is not null
            && roles.Any(role => InteractionRoles.Contains(role)
                && TryGetCaseInsensitiveValue(floorByRole, role, out int floor) && floor > 0
                && TryGetCaseInsensitiveValue(roleCounts, role, out int count) && count <= floor);

    private static FirstPassCard ClassifyFirstPassCard(
        CutLabRoundInputCard card,
        CardFindingTally tally,
        IReadOnlyDictionary<string, CutLabPlanAffinity>? planAffinities,
        bool checkedCommanderThemesAvailable,
        IReadOnlySet<string>? stapleCardNames,
        bool planSignalAvailable,
        IReadOnlyDictionary<string, int>? floorByRole,
        IReadOnlyDictionary<string, int>? roleCounts,
        IReadOnlySet<string> comboProtectedCardNames)
    {
        string? infrastructureReason = InfrastructureReasonFor(card, stapleCardNames);
        bool isInfrastructure = infrastructureReason is not null;
        CutLabPlanAffinity? affinity = isInfrastructure || planAffinities is null
            ? null
            : CutLabPlanAffinityResolver.For(planAffinities, card.Name);
        bool floorHeld = !isInfrastructure && IsFloorHeld(card.Roles, floorByRole, roleCounts);
        // Why: interaction at or below its positive working-list floor ranks at least as on-plan.
        // Why: This returns a sort rank rather than a bool so it can sit in an OrderBy chain without inverting later keys; 0 means off-plan and is proposed first. ComboProtectionRank remains the dominant tier because it is the primary OrderBy key and this rank is only a ThenBy key. OnPlanScoreCap separately keeps one, two, and three-or-more matching signals distinguishable without unbounded growth.
        int planRank = floorHeld ? Math.Max(affinity?.Score ?? 0, 1) : affinity?.Score ?? 0;
        // Why: when the plan signal is available, plan affinity deliberately selects the round and also orders cards within a round.
        string roundKey = isInfrastructure
            ? InfrastructureKey
            : checkedCommanderThemesAvailable
                ? floorHeld || affinity?.IsInCheckedCommanderTheme == true
                    ? tally.Count >= 1 ? Round2Key : Round3Key
                    : Round1Key
                : (tally.Count >= 1, planSignalAvailable && !floorHeld && affinity?.IsOnPlan != true) switch
                {
                    (true, true) => Round1Key,
                    (false, false) => Round3Key,
                    _ => Round2Key,
                };
        // Why: decision 4 and the strict-ordering default keep off-theme role-players in Round 3 regardless of floor holds or findings.
        bool offThemeRolePlayer = checkedCommanderThemesAvailable && !isInfrastructure
            && affinity?.IsInCheckedCommanderTheme != true && card.Roles.Any(OffThemeRolePlayerRoles.Contains);
        bool protectedRoundOneCombo = roundKey == Round1Key && !offThemeRolePlayer
            && comboProtectedCardNames.Contains(CutLabCardNames.Normalize(card.Name));
        if (offThemeRolePlayer || protectedRoundOneCombo)
        {
            roundKey = Round3Key;
        }

        return new FirstPassCard(card, tally, roundKey, planRank, floorHeld, infrastructureReason);
    }

    private static IReadOnlyList<CutLabRoundQueueItem> OrderQueue(
        IEnumerable<FirstPassCard> cards,
        string roundKey,
        IReadOnlySet<string> comboProtectedCardNames,
        IReadOnlyDictionary<string, double>? round3DeltaMagnitudes,
        bool checkedCommanderThemesAvailable,
        bool planSignalAvailable)
    {
        bool isRound1 = roundKey == Round1Key;
        bool isRound3 = roundKey == Round3Key;
        bool isInfrastructure = roundKey == InfrastructureKey;
        // Why: round 3's ascending mana value and the other rounds' descending mana value are intentional as found.
        IComparer<double> manaValueComparer = isRound3
            ? Comparer<double>.Default
            : Comparer<double>.Create((left, right) => right.CompareTo(left));
        // Why: Plan affinity sits below combo protection and above finding tally deliberately: the user's declared plan is a stronger statement of intent than a structural finding count, but combo membership is a hard structural fact that outranks both.
        return cards
            .OrderBy(entry => ComboProtectionRank(comboProtectedCardNames, entry.Card.Name))
            // Why: decision 4 and strict floor ordering require unheld cards first within each combo rank; the 18:43 precedence decision keeps combo protection above this tier.
            .ThenBy(entry => isRound3 && checkedCommanderThemesAvailable && entry.IsFloorHeld ? 1 : 0)
            .ThenBy(entry => isInfrastructure ? 0 : entry.PlanRank)
            .ThenByDescending(entry => isRound1 ? entry.Tally.Count : 0)
            .ThenBy(entry => isRound3 ? Round3DeltaMagnitudeFor(round3DeltaMagnitudes, entry.Card.Name) : 0)
            .ThenBy(entry => entry.Card.ManaValue, manaValueComparer)
            .ThenBy(entry => entry.Card.Name, StringComparer.OrdinalIgnoreCase)
            .Select(entry => ToQueueItem(entry.Card.Name, roundKey, entry.Tally, checkedCommanderThemesAvailable, planSignalAvailable, entry.InfrastructureReason))
            .ToArray();
    }

    private static CutLabRoundQueueItem ToQueueItem(
        string cardName,
        string roundKey,
        CardFindingTally tally,
        bool checkedCommanderThemesAvailable,
        bool planSignalAvailable,
        string? infrastructureReason = null)
        => new(cardName, roundKey, LabelFor(roundKey, checkedCommanderThemesAvailable), tally.Count, tally.Kinds, checkedCommanderThemesAvailable, planSignalAvailable)
        {
            InfrastructureReason = infrastructureReason,
        };

    private static CardFindingTally TallyFor(IReadOnlyDictionary<string, CardFindingTally> tallies, string cardName)
        => tallies.GetValueOrDefault(cardName, CardFindingTally.Empty);

    // Why: returns a sort rank, not a bool, so it can lead an OrderBy chain without inverting the
    // remaining keys. 0 = not a combo piece (proposed first), 1 = combo piece (proposed last).
    private static int ComboProtectionRank(IReadOnlySet<string> comboProtectedCardNames, string cardName)
        => comboProtectedCardNames.Contains(CutLabCardNames.Normalize(cardName)) ? 1 : 0;

    private static string? InfrastructureReasonFor(CutLabRoundInputCard card, IReadOnlySet<string>? stapleCardNames)
        => card switch
        {
            _ when card.IsLand || card.TypeLine.Contains("Land", StringComparison.OrdinalIgnoreCase) =>
                "This land is part of the mana base, so it is proposed after other cut candidates.",
            _ when card.Roles.Contains("ramp", StringComparer.OrdinalIgnoreCase) =>
                "This card provides mana ramp, so it is proposed after other cut candidates.",
            _ when stapleCardNames?.Contains(CutLabCardNames.Normalize(card.Name)) == true =>
                "This card is a staple, so it is proposed after other cut candidates.",
            _ => null,
        };

    private static bool IsSecondPassRound(string roundKey)
        => roundKey is SecondPassDeferredKey or SecondPassRejectedKey;

    private static double Round3DeltaMagnitudeFor(IReadOnlyDictionary<string, double>? deltaMagnitudes, string cardName)
        => deltaMagnitudes is not null && deltaMagnitudes.TryGetValue(cardName, out double magnitude)
            ? magnitude
            : double.PositiveInfinity;

    private static CutLabLockedOvershootAdvisory? BuildLockedOvershootAdvisory(
        IReadOnlyList<CutLabRoundInputCard> workingList,
        IReadOnlyDictionary<string, int>? floorByRole,
        IReadOnlyDictionary<string, int>? roleCounts)
    {
        int lockedCardCount = workingList
            .Where(card => card.IsLocked)
            .Sum(card => card.Quantity);
        if (lockedCardCount <= TargetDeckSize)
        {
            return null;
        }

        IReadOnlyList<CutLabRoundInputCard> lockedCards = workingList
            .Where(card => card.IsLocked && !card.IsCommander)
            .ToArray();
        if (lockedCards.Count == 0)
        {
            return null;
        }

        IReadOnlyList<(string RoleKey, string Name)> rankedCards = lockedCards
            .Select(card => (RoleKey: AdvisoryRoleFor(card.Roles, floorByRole, roleCounts), Name: card.Name, Type: CardTypeLine.PrimaryType(card.TypeLine)))
            .OrderByDescending(entry => HeadroomFor(entry.RoleKey, floorByRole, roleCounts))
            .ThenBy(entry => RolePriority(entry.RoleKey))
            .ThenBy(entry => TypePriority(entry.Type))
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(entry => (entry.RoleKey, entry.Name))
            .ToArray();

        IReadOnlyList<(string RoleKey, string Name)> visibleCards = rankedCards.Take(20).ToArray();
        IReadOnlyList<CutLabLockedOvershootGroup> groups = visibleCards
            .GroupBy(entry => entry.RoleKey, StringComparer.OrdinalIgnoreCase)
            .Select(group => new CutLabLockedOvershootGroup(group.Key, group.Select(entry => entry.Name).ToArray()))
            .ToArray();

        return new CutLabLockedOvershootAdvisory(lockedCardCount - TargetDeckSize, Math.Max(rankedCards.Count - visibleCards.Count, 0), groups);
    }

    private static string AdvisoryRoleFor(
        IReadOnlyList<string> roles,
        IReadOnlyDictionary<string, int>? floorByRole,
        IReadOnlyDictionary<string, int>? roleCounts)
        // Why: a card's cuttability is bounded by its tightest role, so the conservative attribution is the
        // role with the least slack. Attributing the card to a roomier role would understate the cost of cutting it.
        => roles
            // Why: only floor roles have headroom; floor-less roles cannot change attribution.
            .Where(role => CutLabFloorRules.TryGetCanonicalRole(role, out _))
            .Select(NormalizeRoleKey)
            .OrderBy(roleKey => HeadroomFor(roleKey, floorByRole, roleCounts))
            .ThenBy(RolePriority)
            .FirstOrDefault() ?? "other";

    private static int HeadroomFor(
        string roleKey,
        IReadOnlyDictionary<string, int>? floorByRole,
        IReadOnlyDictionary<string, int>? roleCounts)
    {
        string canonicalRoleKey = NormalizeRoleKey(roleKey);
        if (string.Equals(canonicalRoleKey, "other", StringComparison.Ordinal))
        {
            // Why: "other" has no floor to have headroom against, so it is left to the deterministic tiebreak,
            // where it already sits last. Ranking it by raw count would silently promote unclassified cards ahead
            // of every real role, which D-13 does not ask for.
            return 0;
        }

        int count = TryGetCaseInsensitiveValue(roleCounts, canonicalRoleKey, out int resolvedCount) ? resolvedCount : 0;
        int floor = TryGetCaseInsensitiveValue(floorByRole, canonicalRoleKey, out int resolvedFloor) ? resolvedFloor : 0;
        return count - floor;
    }

    private static string NormalizeRoleKey(string? roleKey)
        => CutLabFloorRules.TryGetCanonicalRole(roleKey, out string canonicalRole)
            ? canonicalRole
            : roleKey?.ToLowerInvariant() ?? CutLabRoleKeys.Residual;

    private static bool TryGetCaseInsensitiveValue(
        IReadOnlyDictionary<string, int>? values,
        string roleKey,
        out int value)
    {
        if (values is not null)
        {
            foreach ((string candidateKey, int candidateValue) in values)
            {
                if (string.Equals(candidateKey, roleKey, StringComparison.OrdinalIgnoreCase))
                {
                    value = candidateValue;
                    return true;
                }
            }
        }

        value = 0;
        return false;
    }

    private static int RolePriority(string roleKey)
        => Array.IndexOf(LockedOvershootRoleOrder, NormalizeRoleKey(roleKey)) is int index && index >= 0
            ? index
            : LockedOvershootRoleOrder.Length;

    private static int TypePriority(string primaryType)
        => Array.IndexOf(CutLabRoleAssigner.TypeGroupOrder, primaryType) is int index && index >= 0
            ? index
            : CutLabRoleAssigner.TypeGroupOrder.Length;

    /// <summary>Pairs a cut candidate with its finding tally and plan rank for first-pass round selection.</summary>
    private sealed record FirstPassCard(CutLabRoundInputCard Card, CardFindingTally Tally, string RoundKey, int PlanRank, bool IsFloorHeld, string? InfrastructureReason);

    /// <summary>Summarizes structural finding counts and kinds used to prioritize Cut Lab candidates.</summary>
    private sealed record CardFindingTally(IReadOnlyList<CutLabFindingKind> Kinds)
    {
        public static CardFindingTally Empty { get; } = new([]);

        public int Count => Kinds.Count;
    }
}
