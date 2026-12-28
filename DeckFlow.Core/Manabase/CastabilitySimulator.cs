using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DeckFlow.Core.Manabase;

/// <summary>
/// Seeded Monte-Carlo castability: for one spell it answers the single JOINT event
/// "by my effective on-curve turn T, can I produce ≥ T mana INCLUDING the spell's colored pips?"
/// over many simulated games with a London mulligan.
/// </summary>
/// <remarks>
/// <para>
/// This replaces the old analytic <c>P_mana × P_color</c> independence product, which double-counts
/// the fact that the SAME physical lands supply both mana quantity and colors (so it understated the
/// joint by ~30 points versus an independent community manabase calculator / Karsten model — see phase 64 VALIDATION). A
/// simulation models the correlation directly: one shuffled library, one sequence of land drops, and
/// a single success test that requires enough total mana AND a color assignment that covers every pip.
/// </para>
/// <para>
/// It also bakes in the London mulligan (Karsten/Snail do; the old model didn't), which materially
/// lifts early-land consistency — the single largest source of the gap.
/// </para>
/// <para>
/// <b>Seed:</b> each spell uses a stable hash of its name as the RNG seed, so the result is
/// reproducible across runs and across machines (no global mutable RNG, no wall-clock seed). Two
/// spells with identical profiles but different names get independent — but each individually fixed —
/// streams, which is fine: 20k trials swamps the per-name seed variance to well under a point.
/// </para>
/// </remarks>
public static partial class CastabilitySimulator
{
    // Why: LondonMulliganKeepRule owns the curve bands, while pip matching needs its own stack limit.
    private const int StackPipLimit = 16;

    internal static double MulliganAverage(ManabaseDeck deck) =>
        deck.MulliganAverageManaValue ?? deck.AverageManaValue;

    private const int TrueColorlessBit = 1 << 5;
    private const int SnowBit = 1 << 6;

    /// <summary>Trials per spell. 20k keeps the Monte-Carlo error well under ~0.5 points.</summary>
    public const int DefaultTrials = 20_000;

    // MQ-05: max distinct colors the opening lands must show before a multi-color hand is kept. Capped
    // at 2 (user decision 2026-06-23): want >=2 colors in a 2+ color deck, never demand all of a 3-5c
    // deck's colors in the opener (real play keeps WU in a WUBRG deck). Only consulted when the
    // color-aware-mulligan flag is on AND the deck plays 2+ colors.
    private const int ColorKeepCap = 2;

    // Reusable category for a single library card. Lands carry their color set; ramp carries a deploy
    // cost (its mana value) plus the color set it taps for; filler is everything else.
    /// <summary>Classifies library cards by the mana behavior simulated during opening hands and draw steps.</summary>
    private enum CardKind
    {
        UntappedLand,
        TappedLand,
        ConditionalCountLand,
        Ramp,
        OneShotMana,
        Filler,
    }

    /// <summary>Identifies which cEDH opening-hand plan justified keeping a simulated hand.</summary>
    private enum KeepShape
    {
        None,
        Explosive,
        Engine,
        Bridge,
    }

    /// <summary>Tracks a played land's colors, mana amount, basic types, and turn it becomes usable.</summary>
    private readonly record struct PlayedLand(int Mask, int OnlineTurn, int Amount, int BasicTypeMask,
        bool IsUnsupportedForAnswerHold = false);

    private readonly record struct PlayedRamp(int Mask, int Cost, int OnlineTurn, int Amount, bool IsUnsupportedForAnswerHold);

    /// <summary>Stores compact mana and plan traits for each card processed by Monte Carlo castability trials.</summary>
    private readonly struct LibraryCard
    {
        public LibraryCard(
            CardKind kind,
            int colorMask,
            int deployCost,
            bool isLand,
            double activationWeight = 1.0,
            int manaAmount = 1,
            CountConditionKind countCondition = CountConditionKind.None,
            int countThreshold = 0,
            int countTypeMask = 0,
            int basicTypeMask = 0,
            (int Bit, int Count)[]? rampPips = null,
            PlanRole planRoles = PlanRole.None,
            bool isInteractionSpell = false,
            int planManaValue = 0,
            (int Bit, int Count)[]? planPips = null,
            string? planName = null,
            (int Bit, int Count)[]? oneShotOwnPips = null,
            OneShotMana? ritual = null,
            SpellRequirement? creature = null,
            bool isFinisher = false)
        {
            Kind = kind;
            ColorMask = colorMask;
            DeployCost = deployCost;
            IsLand = isLand;
            ActivationWeight = activationWeight;
            ManaAmount = manaAmount;
            CountCondition = countCondition;
            CountThreshold = countThreshold;
            CountTypeMask = countTypeMask;
            BasicTypeMask = basicTypeMask;
            RampPips = rampPips;
            PlanRoles = planRoles;
            IsInteractionSpell = isInteractionSpell;
            PlanManaValue = planManaValue;
            PlanPips = planPips;
            PlanName = planName;
            OneShotOwnPips = oneShotOwnPips;
            Ritual = ritual;
            Creature = creature;
            IsFinisher = isFinisher;
        }

        /// <summary>
        /// Plan-presence only: the win-directed roles this card fills, or None. Mana-inert — a plan card
        /// is still ordinary non-source filler for every per-spell castability sim; these fields are read
        /// solely by <see cref="SimulatePlanPresence"/>, so tagging them never changes existing results.
        /// </summary>
        public PlanRole PlanRoles { get; }

        /// <summary>
        /// Plan-presence only: pre-permanent-gate interaction truth from <see cref="SpellRequirement"/>.
        /// This lets Shape C count instant/sorcery counterspells whose <see cref="PlanRole.Interaction"/>
        /// bit was intentionally stripped upstream.
        /// </summary>
        public bool IsInteractionSpell { get; }

        /// <summary>Plan-presence only: this plan card's own on-curve turn (its mana value).</summary>
        public int PlanManaValue { get; }

        /// <summary>Plan-presence only: this plan card's colored pip requirement, for its castability test.</summary>
        public (int Bit, int Count)[]? PlanPips { get; }

        /// <summary>Plan-presence only: the plan card's display name, surfaced in a representative opener.</summary>
        public string? PlanName { get; }

        public bool IsPlanCard => PlanRoles != PlanRole.None;

        public bool IsHeldAnswer { get; init; }

        public bool IsUnsupportedForAnswerHold { get; init; }

        public CardKind Kind { get; }

        public (int Bit, int Count)[]? OneShotOwnPips { get; }

        public OneShotMana? Ritual { get; }

        public SpellRequirement? Creature { get; }

        public bool IsFinisher { get; }

        /// <summary>
        /// P4 gated-ramp: the ramp spell's OWN colored pip requirement (the pips needed to CAST it),
        /// so the simulator can refuse to credit a ramp piece the board cannot yet pay the colored cost
        /// for. <see langword="null"/> for non-ramp cards and when the gate is off (legacy path). Empty
        /// means a colorless ramp (only generic mana needed).
        /// </summary>
        public (int Bit, int Count)[]? RampPips { get; }

        /// <summary>Bitmask over the five colors (see <see cref="ColorBit"/>); 0 for colorless-only.</summary>
        public int ColorMask { get; }

        /// <summary>Mana value to deploy a ramp piece (0 = fast mana, plays turn 1). Unused for lands.</summary>
        public int DeployCost { get; }

        public bool IsLand { get; }

        /// <summary>
        /// MQ-02: how much mana this source makes per activation, all of ONE chosen color (Sol Ring /
        /// Ancient Tomb = 2 colorless, Gilded Lotus = 3 of one color). 1 unless the mana-quantity flag
        /// is on. The simulator caps a single source at covering <see cref="ManaAmount"/> pips and locks
        /// them to one color, so a multi-color source can never pay two DIFFERENT colored pips.
        /// </summary>
        public int ManaAmount { get; }

        /// <summary>The per-trial count-condition family for a conditional land; None for all other cards.</summary>
        public CountConditionKind CountCondition { get; }

        /// <summary>The threshold paired with <see cref="CountCondition"/>.</summary>
        public int CountThreshold { get; }

        /// <summary>
        /// Bitmask over the five basic land types used by ELD threshold lands to filter prior lands in
        /// the trial's own <c>landsOnBoard</c> state.
        /// </summary>
        public int CountTypeMask { get; }

        /// <summary>
        /// Bitmask over the land's own basic land types, stored on every played land so ELD threshold
        /// checks can count matching already-played lands per trial.
        /// </summary>
        public int BasicTypeMask { get; }

        /// <summary>
        /// Probability this source is "live" in any given game, in (0,1]. 1.0 for a whole source.
        /// <para>
        /// This is now used ONLY by enabler-conditional granted sources (<see cref="ManaSource.IsConditional"/>):
        /// the 0.25 any-color sources from Cryptolith Rite / Relic of Legends that only produce if the
        /// granter is on the battlefield AND the creature survives. They keep a per-trial Bernoulli roll
        /// at this weight because that dependency is genuinely speculative and out of scope to model fully.
        /// </para>
        /// <para>
        /// Deployable ramp (mana rocks, dorks, MDFC backs, fast mana) and discounted lands (basic-fetch)
        /// are NOT activated this way: they enter the sim at FULL value (1.0) as a single card. They are
        /// cards you draw and play, and the simulator ALREADY models their friction explicitly — deploy
        /// cost (their MV) plus summoning-sickness/online-next-turn timing. The analytic 0.75/0.5/0.67
        /// weights are proxies for THAT SAME friction (used by the color-source counting math), so
        /// re-applying them as activation here would double-discount and push every card's cast % ~5-7
        /// points below the independent community manabase calculator / reality baseline. A drawn-and-cast Sol Ring is a full mana
        /// source.
        /// </para>
        /// </summary>
        public double ActivationWeight { get; init; }

        /// <summary>True when <see cref="ActivationWeight"/> is below a full source (needs a per-trial roll).</summary>
        public bool IsPartial => ActivationWeight < 1.0;
    }

    private static int ColorBit(ManaColor color) => color switch
    {
        ManaColor.White => 1 << 0,
        ManaColor.Blue => 1 << 1,
        ManaColor.Black => 1 << 2,
        ManaColor.Red => 1 << 3,
        ManaColor.Green => 1 << 4,
        _ => 0,
    };

    private static int BasicTypeBit(string type) => type switch
    {
        "Plains" => 1 << 0,
        "Island" => 1 << 1,
        "Swamp" => 1 << 2,
        "Mountain" => 1 << 3,
        "Forest" => 1 << 4,
        _ => 0,
    };

    /// <summary>
    /// Simulate the castability of one spell. The library is built once per call from the deck; the
    /// caller supplies the spell, its colored pips, and its effective on-curve turn (already shifted
    /// by any cost reducer). Returns a <see cref="CardCastability"/> with the simulated cast %.
    /// </summary>
    /// <param name="deck">The classified deck (provides lands, ramp sources, and granted sources).</param>
    /// <param name="librarySize">Cards in the library (deck minus commanders).</param>
    /// <param name="spell">The spell to score.</param>
    /// <param name="effectiveTurn">The turn the spell is cast on curve, after cost reduction.</param>
    /// <param name="genericReduction">Generic mana shaved off the spell's cost by reducers (capped upstream).</param>
    /// <param name="trials">Trial count (default <see cref="DefaultTrials"/>).</param>
    /// <param name="useManaQuantity">
    /// MQ-02 flag (snapshotted once by the caller). When false (default) every source is worth exactly
    /// 1 mana — byte-identical to the pre-MQ-02 behavior. When true, a source pays its
    /// <see cref="ManaSource.ManaAmount"/> in mana (all of one chosen color).
    /// </param>
    /// <param name="colorAwareMulligan">
    /// MQ-05 flag (snapshotted once by the caller). When false (default) the London mulligan keeps on
    /// land COUNT only — byte-identical to the pre-MQ-05 behavior. When true AND the deck plays 2+
    /// colors, a non-forced keep also requires the opening lands to show enough distinct colors (see
    /// <see cref="ColorKeepCap"/>). Mono-color decks are byte-identical even when this is true.
    /// </param>
    /// <param name="gateRampOnCastable">
    /// P4 gated-ramp flag (snapshotted once by the caller, tied to the land-ramp-sim flag). When false
    /// (default) a drawn ramp piece is deployed as soon as its DEPLOY COST is affordable by generic mana
    /// — byte-identical to the pre-fix behavior. When true, a ramp piece is deployed only when the
    /// board's online sources can also pay the ramp's OWN COLORED cost (mirrors 17Lands: a ramp source
    /// is credited only once the ramp itself was castable), so an un-castable ramp never inflates the
    /// spell's mana.
    /// </param>
    /// <param name="ritualBurst">
    /// Ritual burst flag (snapshotted once by the caller). When false (default) one-shot mana cards are
    /// excluded from the simulated library and no burst logic runs — byte-identical to the pre-feature
    /// behavior. When true, instant/sorcery rituals already classified into <see cref="ManabaseDeck.OneShots"/>
    /// may add their net mana to the tracked spell's cast-attempt turn when their condition is met
    /// and the pre-burst pool can pay the ritual's own cost.
    /// </param>
    /// <param name="colorlessSnow">
    /// When true, true colorless <c>{C}</c> pips and snow <c>{S}</c> pips are enforced as distinct
    /// mask bits (bit 5 = produces colorless, bit 6 = snow source). When false (default), the historic
    /// path drops colorless-folded pips exactly as before.
    /// </param>
    public static CardCastability Simulate(
        ManabaseDeck deck,
        int librarySize,
        SpellRequirement spell,
        int effectiveTurn,
        int genericReduction,
        int trials = DefaultTrials,
        bool useManaQuantity = false,
        bool colorAwareMulligan = false,
        bool gateRampOnCastable = false,
        bool ritualBurst = false,
        bool colorlessSnow = false)
        => SimulateCore(deck, librarySize, spell, effectiveTurn, genericReduction, trials, useManaQuantity,
            colorAwareMulligan, gateRampOnCastable, ritualBurst, colorlessSnow, null, out _);

    /// <summary>
    /// Estimates the first commander cast through an inclusive deadline, without commander tax,
    /// assumed cost reducers, or mana from the other commander. The spell requirement can carry a cost override.
    /// </summary>
    public static CommanderDeadlineResult SimulateCommanderDeadline(
        ManabaseDeck deck,
        SpellRequirement commander,
        int deadlineTurn,
        int trials = DefaultTrials,
        bool useManaQuantity = false,
        bool colorAwareMulligan = false,
        bool gateRampOnCastable = false,
        bool ritualBurst = false,
        bool colorlessSnow = false,
        string? holdAnswerName = null)
    {
        ArgumentNullException.ThrowIfNull(deck);
        ArgumentNullException.ThrowIfNull(commander);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(deadlineTurn);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(trials);
        if (!commander.IsCommander)
        {
            throw new ArgumentException("The spell must be a commander.", nameof(commander));
        }

        SimulateCore(deck, deck.TotalCards - deck.CommanderCount, commander, commander.ManaValue,
            genericReduction: 0, trials, useManaQuantity, colorAwareMulligan, gateRampOnCastable, ritualBurst,
            colorlessSnow, deadlineTurn, out CommanderDeadlineResult? result, holdAnswerName);
        return result!;
    }

    private static CardCastability SimulateCore(
        ManabaseDeck deck,
        int librarySize,
        SpellRequirement spell,
        int effectiveTurn,
        int genericReduction,
        int trials,
        bool useManaQuantity,
        bool colorAwareMulligan,
        bool gateRampOnCastable,
        bool ritualBurst,
        bool colorlessSnow,
        int? commanderDeadline,
        out CommanderDeadlineResult? deadlineResult,
        string? holdAnswerName = null)
    {
        ArgumentNullException.ThrowIfNull(deck);
        ArgumentNullException.ThrowIfNull(spell);

        // 70-03b: exclude one same-name land-ramp source when scoring this spell's own row (a card
        // cannot ramp itself out). No-op unless this spell is a modeled land-ramp source.
        List<LibraryCard> library = BuildLibrary(
            deck, librarySize, useManaQuantity, gateRampOnCastable, ritualBurst, colorlessSnow, excludeSourceName: spell.Name);

        // MQ-05: distinct colors the deck actually demands across all spell pips (capped at 5). Only
        // computed when the flag is on; <=1 makes the color gate a no-op (mono decks stay identical).
        int deckColorCount = colorAwareMulligan ? DeckColorCount(deck) : 0;

        // The spell's effective cost: colored pips (immutable) plus generic. Reducers only shave
        // generic mana, and never below the pip count — the floor is enforced by the caller via
        // effectiveTurn, but we also clamp generic here so a deep reducer can't go negative.
        int totalPips = spell.Pips
            .Where(p => p.Key != ManaColor.Colorless && p.Value > 0)
            .Sum(p => p.Value);
        if (colorlessSnow)
        {
            totalPips += spell.TrueColorlessPips + spell.SnowPips;
        }
        int printedGeneric = Math.Max(0, spell.ManaValue - totalPips);
        int effectiveGeneric = Math.Max(0, printedGeneric - Math.Max(0, genericReduction));
        int effectiveCost = Math.Max(commanderDeadline.HasValue ? 0 : 1, effectiveGeneric + totalPips);

        // The colored pips as (bit, count) pairs for the greedy color-coverage check.
        (int Bit, int Count)[] pipReq = PipArray(spell, colorlessSnow);
        AnswerHoldGoal? holdGoal = holdAnswerName is null ? null
            : new AnswerHoldGoal(deck, holdAnswerName, library, pipReq, effectiveCost, colorlessSnow);

        int turn = Math.Max(1, effectiveTurn);

        // Stable per-spell seed (no global mutable RNG; reproducible across runs/machines).
        var rng = new Random(StableSeed(spell.Name));

        int successes = 0;
        int manaShortFailures = 0; // had wrong/short mana count regardless of colors
        int colorShortFailures = 0; // had enough total mana but couldn't cover the pips
        long delaySum = 0; // sum of max(0, firstCastableTurn - onCurveTurn) over all trials
        bool trackEarlyCast = commanderDeadline is null && spell.IsCommander && turn > 1;
        int[] earlyCastByTurn = trackEarlyCast ? new int[turn - 1] : Array.Empty<int>();
        int turn1UntappedSuccesses = 0; // TAP-02: trials with >=1 untapped/usable source on turn 1
        int byTurn3HoldableSuccesses = 0; // cEDH lens seed: trials castable from online sources on turns 1-3

        // MULLIGAN-01..04: pure-observation keep-size counters + up to 3 representative openers,
        // bucketed by the keep VALUE LondonMulligan RETURNS (never the mulligan-depth index).
        int keepableTrials = 0;
        int kept7 = 0;
        int mulliganTo6 = 0;
        int mulliganTo5 = 0;
        var openerSamples = new List<OpeningHandSample>(3);

        // The deck's color-keep target for HasPlan, computed once (independent of colorAwareMulligan —
        // do NOT reuse `deckColorCount`, which is 0 when that flag is off).
        int planColorTarget = Math.Min(DeckColorCount(deck), ColorKeepCap);

        // Scratch arrays reused across trials to keep allocations low.
        int[] deck0 = new int[library.Count];
        for (int i = 0; i < library.Count; i++)
        {
            deck0[i] = i;
        }

        int[] shuffled = new int[library.Count];
        var availableColors = new List<(int Mask, int Amount)>(20); // online sources as (mask, mana amount)
        var byTurn3Colors = new List<(int Mask, int Amount)>(20); // mirrored turn-1/2/3 online-source view
        var onlineLandMasks = new List<int>(20); // scratch: lands whose online-turn <= currentTurn (masks only)
        var gameScratch = new GameScratch();

        // Partial sources (FINDING-2 MEDIUM): indices of sub-1 cards needing a per-trial Bernoulli roll.
        // `active[i]` is true when card i is live this trial; full cards are always active, partials are
        // active with probability == ActivationWeight. Inactive partials are treated as inert filler.
        int[] partialIndices = Enumerable.Range(0, library.Count).Where(i => library[i].IsPartial).ToArray();
        bool[] active = new bool[library.Count];
        Array.Fill(active, true); // full sources stay active all trials; DealHand re-rolls only partials

        // We only ever inspect the opening 7 plus one draw per turn (every turn, including turn 1
        // — Commander is multiplayer), so shuffling the first (7 + turn) slots is sufficient and
        // far cheaper than a full Fisher-Yates of ~99 cards.
        // Critically it must cover BOTH the mulligan look AND every per-turn draw — otherwise the
        // un-shuffled tail (which BuildLibrary front-loads with sources) biases draws land-heavy.
        // Deadline variants use the same complete shuffle so changing the deadline holds the sampled decks fixed.
        int prefix = commanderDeadline.HasValue ? library.Count : Math.Min(library.Count, 7 + turn + GraceWindow(turn) + 2);

        for (int t = 0; t < trials; t++)
        {
            // Deal this trial's hand (rolls partials before the shuffle so an inactive partial counts as
            // inert for land-counts, reshuffles the prefix, runs the London mulligan).
            int keptSize = DealHand(
                library, shuffled, deck0, active, partialIndices, rng,
                MulliganAverage(deck), prefix, deck.IsSingleton, colorAwareMulligan, deckColorCount);
            // Tiny decks (some unit fixtures) can be smaller than a 7-card opener — clamp the hand.
            int handCount = Math.Min(library.Count, keptSize);

            // MULLIGAN STAGE 1 (pure observation, no rng draw): bucket by the RETURNED keep value —
            // a singleton's depth-1 Commander free mulligan still returns 7, so it lands in Kept7Trials,
            // never MulliganTo6Trials. Also stash this trial's kept-hand composition (if this is the
            // first trial to observe this keptSize) for the STAGE 2 sample built after SimulateGame,
            // once firstCastableTurn is known.
            switch (keptSize)
            {
                case 7:
                    kept7++;
                    break;
                case 6:
                    mulliganTo6++;
                    break;
                case 5:
                    mulliganTo5++;
                    break;
                default:
                    // Defensive: LondonMulligan's schedule only ever returns 7/6/5. An unexpected value
                    // is observed but deliberately not miscounted into any bucket.
                    break;
            }

            if (keptSize >= 6)
            {
                keepableTrials++;
            }

            // Only sample a fully-dealt hand: handCount = Math.Min(library.Count, keptSize) clamps below
            // keptSize only for a degenerate sub-7-card library, where the composition tally (over
            // handCount) could not sum to the displayed KeptCards (keptSize). Real 99-card decks always
            // satisfy handCount == keptSize, so this is a no-op there and merely suppresses a
            // self-contradicting opener readout for tiny partial pastes.
            bool needSample = openerSamples.Count < 3 && handCount == keptSize && !openerSamples.Any(s => s.KeptCards == keptSize);
            int stashedLands = 0, stashedRamp = 0, stashedOther = 0, stashedColors = 0;
            string stashedDecision = string.Empty;
            if (needSample)
            {
                (stashedLands, stashedRamp, stashedOther, stashedColors) = TallyHandComposition(library, shuffled, active, handCount);
                stashedDecision = DecisionLabel(keptSize);
            }

            bool success = SimulateGame(
                library, shuffled, active, handCount, turn, effectiveCost, pipReq, availableColors, byTurn3Colors, onlineLandMasks, gameScratch,
                gateRampOnCastable, ritualBurst, (spell.Name, -1, spell.IsFinisher),
                trackEarlyCast, out bool manaShort, out bool colorShort, out int firstCastableTurn,
                out int firstEarlyCastableTurn,
                out bool hadUntappedT1, out bool hadByTurn3Holdable, commanderDeadline, holdGoal);

            // MULLIGAN STAGE 2 (pure observation, no rng draw): build the sample now that
            // firstCastableTurn is known, attributing it to THIS row's tracked spell.
            if (needSample)
            {
                bool onCurveCastable = firstCastableTurn <= turn;
                bool hasPlan = stashedLands >= 2 && stashedColors >= planColorTarget && onCurveCastable;
                openerSamples.Add(new OpeningHandSample
                {
                    Lands = stashedLands,
                    Colors = stashedColors,
                    RampPieces = stashedRamp,
                    OtherCards = stashedOther,
                    KeptCards = keptSize,
                    Decision = stashedDecision,
                    TrackedSpellName = spell.Name,
                    TrackedOnCurveTurn = turn,
                    OnCurveCastable = onCurveCastable,
                    HasPlan = hasPlan,
                });
            }

            // Delay this trial: how many turns LATE the spell first became castable, floored at 0
            // (a spell never tests as castable before its on-curve turn, so this is already >= 0).
            delaySum += Math.Max(0, firstCastableTurn - turn);

            if (firstEarlyCastableTurn > 0 && firstEarlyCastableTurn < turn)
            {
                earlyCastByTurn[firstEarlyCastableTurn - 1]++;
            }

            if (hadUntappedT1)
            {
                turn1UntappedSuccesses++;
            }

            if (hadByTurn3Holdable)
            {
                byTurn3HoldableSuccesses++;
            }

            if (success)
            {
                successes++;
            }
            else if (manaShort)
            {
                manaShortFailures++;
            }
            else if (colorShort)
            {
                colorShortFailures++;
            }
        }

        deadlineResult = commanderDeadline is int deadline
            ? BuildDeadlineResult(spell.Name, deadline, trials, successes, manaShortFailures, colorShortFailures,
                library, pipReq, ritualBurst) with
            {
                AnswerHold = holdGoal?.BuildResult(trials, successes),
            }
            : null;

        int castPercent = Math.Clamp((int)Math.Round(100.0 * successes / trials), 0, 100);
        IReadOnlyList<int> earlyCastPercents = Array.Empty<int>();
        if (earlyCastByTurn.Length > 0)
        {
            var cumulativeCounts = new int[earlyCastByTurn.Length];
            int runningCount = 0;
            for (int i = 0; i < earlyCastByTurn.Length; i++)
            {
                runningCount += earlyCastByTurn[i];
                cumulativeCounts[i] = runningCount;
            }

            var percents = new int[cumulativeCounts.Length];
            for (int i = 0; i < cumulativeCounts.Length; i++)
            {
                percents[i] = Math.Clamp((int)Math.Round(100.0 * cumulativeCounts[i] / trials), 0, 100);
            }

            earlyCastPercents = percents;
        }
        string limiting = DeriveLimitingFactor(pipReq.Length == 0, manaShortFailures, colorShortFailures, spell);
        double averageDelay = trials > 0 ? Math.Round((double)delaySum / trials, 1) : 0;

        return new CardCastability
        {
            Name = spell.Name,
            ManaValue = spell.ManaValue,
            OnCurveTurn = turn,
            CastPercent = castPercent,
            EarlyCastPercents = earlyCastPercents,
            LimitingFactor = limiting,
            IsCommander = spell.IsCommander,
            IsCostOverridden = spell.IsCostOverridden,
            AverageDelay = averageDelay,
            Turn1UntappedTrials = turn1UntappedSuccesses,
            ByTurn3HoldableTrials = byTurn3HoldableSuccesses,
            KeepableTrials = keepableTrials,
            Kept7Trials = kept7,
            MulliganTo6Trials = mulliganTo6,
            MulliganTo5Trials = mulliganTo5,
            RepresentativeOpeners = openerSamples,
        };
    }

    private static CommanderDeadlineResult BuildDeadlineResult(
        string commanderName,
        int deadline,
        int trials,
        int castTrials,
        int manaShortTrials,
        int colorShortTrials,
        IReadOnlyList<LibraryCard> library,
        (int Bit, int Count)[] pipReq,
        bool ritualBurst)
    {
        int neededPipMask = 0;
        foreach ((int bit, _) in pipReq)
        {
            neededPipMask |= bit;
        }

        int lands = 0;
        int ramp = 0;
        int ritualCards = 0;
        int compatible = 0;
        foreach (LibraryCard card in library)
        {
            if (card.IsLand || card.Kind == CardKind.Ramp)
            {
                lands += card.IsLand ? 1 : 0;
                ramp += card.Kind == CardKind.Ramp ? 1 : 0;
                if (neededPipMask == 0 || (card.ColorMask & neededPipMask) != 0)
                {
                    compatible++;
                }
            }
            else if (card.Kind == CardKind.OneShotMana)
            {
                ritualCards++;
            }
        }

        int cardsSeen = (int)Math.Min(library.Count, 7L + deadline);
        double naturalDrawPercent = 100 * Hypergeometric.AtLeast(library.Count, compatible, cardsSeen, 1);
        return new CommanderDeadlineResult(commanderName, deadline, trials, castTrials, manaShortTrials, colorShortTrials,
            library.Count, lands, ramp, ritualCards, ritualBurst, compatible, cardsSeen, naturalDrawPercent);
    }

    // ---- library construction -------------------------------------------------------------

    /// <summary>
    /// Plan-presence: the share of KEEPABLE opening hands that hold a win-directed card castable on its
    /// own mana-value turn. When <paramref name="keepShapes"/> is enabled in cEDH mode, the same pass
    /// also applies the three-shape keep gate from MBGAP-11 CONTEXT §5.1: explosive start (Shape A),
    /// early engine (Shape B), or interaction bridge (Shape C). Returns an all-zero result when the deck
    /// carries no plan-tagged spell (flag off / nothing classified).
    /// </summary>
    public static ManabasePlanPresence SimulatePlanPresence(
        ManabaseDeck deck,
        int librarySize,
        int trials = DefaultTrials,
        bool useManaQuantity = false,
        bool colorAwareMulligan = false,
        bool gateRampOnCastable = false,
        bool ritualBurst = false,
        bool colorlessSnow = false,
        ManabaseMode mode = ManabaseMode.Casual,
        bool keepShapes = false)
    {
        ArgumentNullException.ThrowIfNull(deck);

        bool shapeGateActive = keepShapes && mode == ManabaseMode.Cedh;
        IReadOnlyList<LibraryCard> library =
            BuildLibrary(
                deck,
                librarySize,
                useManaQuantity,
                gateRampOnCastable,
                ritualBurst,
                colorlessSnow,
                excludeSourceName: null,
                includeInteractionSpellCards: shapeGateActive);

        var planIndices = new List<int>();
        int maxPlanTurn = 1;
        for (int i = 0; i < library.Count; i++)
        {
            if (library[i].IsPlanCard || (shapeGateActive && library[i].IsInteractionSpell))
            {
                planIndices.Add(i);
                maxPlanTurn = Math.Max(maxPlanTurn, Math.Max(1, library[i].PlanManaValue));
                if (shapeGateActive && library[i].IsInteractionSpell)
                {
                    maxPlanTurn = Math.Max(maxPlanTurn, CedhMulliganCalibration.RepresentativeLineTurnCap);
                }
            }
        }

        PlanRole[] singleRoles = { PlanRole.Payoff, PlanRole.Engine, PlanRole.TutorCombo, PlanRole.Interaction };
        var roleCounts = new Dictionary<PlanRole, int>();
        foreach (PlanRole role in singleRoles)
        {
            roleCounts[role] = 0;
        }

        if (planIndices.Count == 0 || trials <= 0)
        {
            return new ManabasePlanPresence
            {
                PayoffPercent = 0,
                PayoffBand = PlanPayoffBand(0),
                PlanPresencePercent = 0,
                Band = PlanPresenceBand(0),
                RolePercents = roleCounts,
                KeepableTrials = 0,
            };
        }

        int deckColorCount = colorAwareMulligan ? DeckColorCount(deck) : 0;

        // Stable deck-independent seed: plan-presence is deck-level (not tied to any one tracked spell),
        // so a fixed seed keeps the result reproducible across runs of the same deck.
        var rng = new Random(StableSeed("__deckflow_plan_presence__"));

        int[] deck0 = Enumerable.Range(0, library.Count).ToArray();
        int[] shuffled = new int[library.Count];
        var availableColors = new List<(int Mask, int Amount)>(20);
        var onlineLandMasks = new List<int>(20);
        var gameScratch = new GameScratch();
        int[] partialIndices = Enumerable.Range(0, library.Count).Where(i => library[i].IsPartial).ToArray();
        bool[] active = new bool[library.Count];
        Array.Fill(active, true); // full sources stay active all trials; DealHand re-rolls only partials
        // Each card's slot in the shuffled prefix, rebuilt per trial so the "is this plan card drawn by
        // its on-curve turn?" check is an O(1) lookup instead of an O(prefix) scan per plan card.
        int[] posInPrefix = new int[library.Count];

        // The window must cover the opener plus one draw per turn out to the latest plan card's on-curve
        // turn (+ grace + margin), the same prefix rule the per-spell sim uses.
        int prefix = Math.Min(library.Count, 7 + maxPlanTurn + GraceWindow(maxPlanTurn) + 2);

        int keepable = 0;
        int withPlan = 0;
        int planKeepable = 0;
        int explosiveKeepable = 0;
        int engineKeepable = 0;
        int bridgeKeepable = 0;
        List<SpellRequirement> commanders = shapeGateActive
            ? deck.Spells.Where(spell => spell.IsCommander).ToList()
            : new List<SpellRequirement>();

        // Representative openers, one per kept size (index 0 = kept 7, 1 = mull-to-6, 2 = mull-to-5), each
        // PREFERRING a hand that holds a plan. A depth is "locked" once a plan-having hand is stored, so we
        // stop the (comparatively costly) per-card plan evaluation for it. Unlike the plan-presence PERCENT
        // — measured over keepable hands only — the mull-to-5 opener is sampled too, so the display shows a
        // representative hand at every depth (a mull-5 that still holds a castable plan is a reassuring read).
        var openerByDepth = new OpeningHandSample?[3];
        var depthPlanLocked = new bool[3];

        // Mull-to-5 (depth 2) is the only depth whose plan evaluation is NOT already paid for by the
        // keepable-% stats, so a deck that never yields a castable-plan mull-5 hand would otherwise re-run
        // the full planIndices × SimulateGame eval on every mull-5 trial for the whole run. Cap the depth-2
        // sampling attempts: the first mull-5 trial stores a (no-plan) sample immediately, and a plan-having
        // mull-5 hand — when one exists — is found within a few attempts, so this bound only trims the
        // pathological no-plan tail. Depths 0/1 need no cap (their eval runs for stats regardless).
        const int Mull5SampleAttemptCap = 200;
        int mull5SampleAttempts = 0;

        for (int t = 0; t < trials; t++)
        {
            int keptSize = DealHand(
                library, shuffled, deck0, active, partialIndices, rng,
                MulliganAverage(deck), prefix, deck.IsSingleton, colorAwareMulligan, deckColorCount);

            int depthIdx = keptSize switch { 7 => 0, 6 => 1, 5 => 2, _ => -1 };

            // Plan-presence PERCENT is measured over KEEPABLE hands only (kept 7 or mull-to-6) — a
            // mull-to-5 is not a hand you kept on purpose. The OPENER sample, however, is collected at
            // every depth (including 5) while that depth still lacks a plan hand (depth 2 also honoring the
            // attempt cap above so a plan-less deck cannot burn the eval on every mull-5 trial).
            bool countsForStats = keptSize >= 6;
            bool wantSample = depthIdx >= 0 && !depthPlanLocked[depthIdx]
                && (depthIdx != 2 || mull5SampleAttempts < Mull5SampleAttemptCap);
            if (!countsForStats && !wantSample)
            {
                continue; // mull-to-5 whose opener is already plan-locked or attempt-capped: nothing to do
            }

            int handCount = Math.Min(library.Count, keptSize);

            // Invert the shuffled prefix once for this trial so each plan card's position is O(1).
            Array.Fill(posInPrefix, -1);
            for (int p = 0; p < prefix; p++)
            {
                posInPrefix[shuffled[p]] = p;
            }

            // Accumulate every role the hand can cast on curve (for the per-role stats) while capturing the
            // FIRST satisfying plan card (its name + on-curve turn) to name in the representative opener.
            PlanRole rolesThisHand = PlanRole.None;
            string planName = string.Empty;
            int planTurnHit = 0;
            bool shapeExplosive = false;
            bool shapeEngine = false;
            int bridgeInteractionCount = 0;
            foreach (int planIdx in planIndices)
            {
                LibraryCard planCard = library[planIdx];
                int planTurn = Math.Max(1, library[planIdx].PlanManaValue);

                // Is this plan card drawn by its on-curve turn? Opening cards (pos < handCount) are seen
                // at turn 0; a card at position p is drawn on turn (p - handCount + 1) — one draw per turn
                // including turn 1. Beyond the shuffled prefix it is never seen this trial.
                int pos = posInPrefix[planIdx];

                if (pos < 0)
                {
                    continue;
                }

                int drawnByTurn = pos < handCount ? 0 : pos - handCount + 1;
                if (drawnByTurn > planTurn)
                {
                    if (!(shapeGateActive
                        && planCard.IsInteractionSpell
                        && drawnByTurn <= CedhMulliganCalibration.RepresentativeLineTurnCap))
                    {
                        continue;
                    }
                }

                if (shapeGateActive
                    && planCard.IsInteractionSpell
                    && drawnByTurn <= CedhMulliganCalibration.RepresentativeLineTurnCap)
                {
                    bridgeInteractionCount++;
                }

                if (planCard.PlanRoles == PlanRole.None)
                {
                    continue;
                }

                // Castable by its on-curve turn? Reuse the full board sim for a spell of this card's cost.
                (int Bit, int Count)[] pips = planCard.PlanPips ?? Array.Empty<(int, int)>();
                bool castable = SimulateGame(
                    library, shuffled, active, handCount, planTurn, planTurn, pips,
                    availableColors, null, onlineLandMasks, gameScratch, gateRampOnCastable, ritualBurst,
                    (planCard.PlanName, planIdx, planCard.IsFinisher),
                    out _, out _, out int firstCastableTurn, out _, out _);

                if (castable && firstCastableTurn <= planTurn)
                {
                    rolesThisHand |= planCard.PlanRoles;
                    if (planName.Length == 0)
                    {
                        planName = planCard.PlanName ?? string.Empty;
                        planTurnHit = planTurn;
                    }
                }

                if (!shapeGateActive)
                {
                    continue;
                }

                if (!shapeExplosive
                    && drawnByTurn <= CedhMulliganCalibration.TurnCapExplosive
                    && (planCard.PlanRoles.HasFlag(PlanRole.Payoff) || planCard.PlanRoles.HasFlag(PlanRole.TutorCombo)))
                {
                    bool castableExplosive = SimulateGame(
                        library, shuffled, active, handCount,
                        CedhMulliganCalibration.TurnCapExplosive,
                        planTurn,
                        pips,
                        availableColors, null, onlineLandMasks, gameScratch, gateRampOnCastable, ritualBurst,
                        (planCard.PlanName, planIdx, planCard.IsFinisher),
                        out _, out _, out int firstExplosiveTurn, out _, out _);
                    shapeExplosive = castableExplosive && firstExplosiveTurn <= CedhMulliganCalibration.TurnCapExplosive;
                }

                if (!shapeEngine
                    && drawnByTurn <= CedhMulliganCalibration.TurnCapEngine
                    && planCard.PlanRoles.HasFlag(PlanRole.Engine))
                {
                    bool castableEngine = SimulateGame(
                        library, shuffled, active, handCount,
                        CedhMulliganCalibration.TurnCapEngine,
                        planTurn,
                        pips,
                        availableColors, null, onlineLandMasks, gameScratch, gateRampOnCastable, ritualBurst,
                        (planCard.PlanName, planIdx, planCard.IsFinisher),
                        out _, out _, out int firstEngineTurn, out _, out _);
                    shapeEngine = castableEngine && firstEngineTurn <= CedhMulliganCalibration.TurnCapEngine;
                }
            }

            bool shapeBridge = false;
            KeepShape keepShape = KeepShape.None;
            if (shapeGateActive)
            {
                (int lands, int ramp, _, _) = TallyHandComposition(library, shuffled, active, handCount);
                shapeBridge = bridgeInteractionCount >= CedhMulliganCalibration.BridgeInteractionMin
                    && lands + ramp >= CedhMulliganCalibration.BridgeDevelopmentMin;

                if (!shapeExplosive)
                {
                    foreach (SpellRequirement commander in commanders)
                    {
                        int commanderTargetTurn = Math.Max(1, Math.Min(
                            CedhMulliganCalibration.TurnCapExplosive,
                            Math.Max(1, commander.ManaValue - 1)));
                        bool castableCommander = SimulateGame(
                            library, shuffled, active, handCount,
                            commanderTargetTurn,
                            Math.Max(1, commander.ManaValue),
                            PipArray(commander, colorlessSnow),
                            availableColors, null, onlineLandMasks, gameScratch, gateRampOnCastable, ritualBurst,
                            (commander.Name, -1, false),
                            out _, out _, out int firstCommanderTurn, out _, out _);
                        if (castableCommander && firstCommanderTurn <= commanderTargetTurn)
                        {
                            shapeExplosive = true;
                            break;
                        }
                    }
                }

                keepShape = WinningKeepShape(shapeExplosive, shapeEngine, shapeBridge);
            }

            if (countsForStats)
            {
                keepable++;
                if (rolesThisHand != PlanRole.None)
                {
                    withPlan++;
                    foreach (PlanRole role in singleRoles)
                    {
                        if (rolesThisHand.HasFlag(role))
                        {
                            roleCounts[role]++;
                        }
                    }
                }

                if (shapeGateActive && keepShape != KeepShape.None)
                {
                    planKeepable++;
                    switch (keepShape)
                    {
                        case KeepShape.Explosive:
                            explosiveKeepable++;
                            break;
                        case KeepShape.Engine:
                            engineKeepable++;
                            break;
                        case KeepShape.Bridge:
                            bridgeKeepable++;
                            break;
                    }
                }
            }

            if (wantSample)
            {
                if (depthIdx == 2)
                {
                    mull5SampleAttempts++;
                }

                bool hasPlan = rolesThisHand != PlanRole.None;

                // Store when the bucket is empty, or upgrade the stored no-plan hand to a plan one. The
                // depth is unlocked here (wantSample), so any stored sample necessarily has HasPlan == false
                // — hence the condition is just "empty, or this hand has a plan".
                if (openerByDepth[depthIdx] is null || hasPlan)
                {
                    openerByDepth[depthIdx] = BuildPlanOpenerSample(
                        library, shuffled, active, handCount, keptSize, hasPlan, planName, planTurnHit, keepShape, shapeGateActive);
                }

                if (hasPlan)
                {
                    depthPlanLocked[depthIdx] = true;
                }
            }
        }

        // Non-null depth buckets, kept in 7 → 6 → 5 order. OfType drops the nulls and yields the
        // non-nullable element type (no nullable-flow warning).
        List<OpeningHandSample> openers = openerByDepth.OfType<OpeningHandSample>().ToList();

        int percent = keepable > 0 ? (int)Math.Round(100.0 * withPlan / keepable) : 0;
        int planKeepablePercent = shapeGateActive && trials > 0 ? (int)Math.Round(100.0 * planKeepable / trials) : 0;
        var rolePercents = new Dictionary<PlanRole, int>();
        foreach (PlanRole role in singleRoles)
        {
            rolePercents[role] = keepable > 0 ? (int)Math.Round(100.0 * roleCounts[role] / keepable) : 0;
        }

        int payoffPercent = rolePercents[PlanRole.Payoff];
        return new ManabasePlanPresence
        {
            PayoffPercent = payoffPercent,
            PayoffBand = PlanPayoffBand(payoffPercent),
            PlanPresencePercent = percent,
            Band = PlanPresenceBand(percent),
            RolePercents = rolePercents,
            KeepableTrials = keepable,
            RepresentativeOpeners = openers,
            PlanKeepablePercent = planKeepablePercent,
            PlanKeepableBand = shapeGateActive ? KeepableBand(planKeepablePercent) : string.Empty,
            ShapeExplosivePercent = shapeGateActive && keepable > 0 ? (int)Math.Round(100.0 * explosiveKeepable / keepable) : 0,
            ShapeEnginePercent = shapeGateActive && keepable > 0 ? (int)Math.Round(100.0 * engineKeepable / keepable) : 0,
            ShapeBridgePercent = shapeGateActive && keepable > 0 ? (int)Math.Round(100.0 * bridgeKeepable / keepable) : 0,
        };
    }

    /// <summary>
    /// D-03 casual curve coverage: average number of turns 1-5 where the hand plus natural draws can
    /// cast at least one non-commander, non-mana-source spell. Role-independent and flag-gated by the
    /// analyzer, so flag-off callers add no extra simulation work.
    /// </summary>
    public static double SimulateCurveCoverage(
        ManabaseDeck deck,
        int librarySize,
        int trials = DefaultTrials,
        bool useManaQuantity = false,
        bool colorAwareMulligan = false,
        bool gateRampOnCastable = false,
        bool ritualBurst = false,
        bool colorlessSnow = false)
    {
        ArgumentNullException.ThrowIfNull(deck);

        if (trials <= 0)
        {
            return 0.0;
        }

        IReadOnlyList<LibraryCard> library = BuildLibrary(
            deck, librarySize, useManaQuantity, gateRampOnCastable, ritualBurst, colorlessSnow,
            excludeSourceName: null, includeInteractionSpellCards: false, includeCurveCoverageSpellCards: true);
        int deckColorCount = colorAwareMulligan ? DeckColorCount(deck) : 0;

        int[] candidateIndices = Enumerable.Range(0, library.Count)
            .Where(i => library[i].PlanName is not null && library[i].PlanManaValue > 0)
            .ToArray();
        if (candidateIndices.Length == 0)
        {
            return 0.0;
        }

        var rng = new Random(StableSeed("__deckflow_curve_coverage__"));
        int[] deck0 = Enumerable.Range(0, library.Count).ToArray();
        int[] shuffled = new int[library.Count];
        var availableColors = new List<(int Mask, int Amount)>(20);
        var onlineLandMasks = new List<int>(20);
        var gameScratch = new GameScratch();
        int[] partialIndices = Enumerable.Range(0, library.Count).Where(i => library[i].IsPartial).ToArray();
        bool[] active = new bool[library.Count];
        Array.Fill(active, true);
        int[] posInPrefix = new int[library.Count];
        int prefix = Math.Min(library.Count, 7 + 5 + GraceWindow(5) + 2);

        double coveredTurnSum = 0.0;
        for (int t = 0; t < trials; t++)
        {
            int keptSize = DealHand(
                library, shuffled, deck0, active, partialIndices, rng,
                MulliganAverage(deck), prefix, deck.IsSingleton, colorAwareMulligan, deckColorCount);
            int handCount = Math.Min(library.Count, keptSize);

            Array.Fill(posInPrefix, -1);
            for (int p = 0; p < prefix; p++)
            {
                posInPrefix[shuffled[p]] = p;
            }

            int coveredTurns = 0;
            for (int turn = 1; turn <= 5; turn++)
            {
                foreach (int candidateIdx in candidateIndices)
                {
                    LibraryCard spellCard = library[candidateIdx];
                    if (spellCard.PlanManaValue > turn)
                    {
                        continue;
                    }

                    int pos = posInPrefix[candidateIdx];
                    if (pos < 0)
                    {
                        continue;
                    }

                    int drawnByTurn = pos < handCount ? 0 : pos - handCount + 1;
                    if (drawnByTurn > turn)
                    {
                        continue;
                    }

                    bool castable = SimulateGame(
                        library, shuffled, active, handCount, turn, spellCard.PlanManaValue,
                        spellCard.PlanPips ?? Array.Empty<(int, int)>(),
                        availableColors, null, onlineLandMasks, gameScratch, gateRampOnCastable, ritualBurst,
                        (spellCard.PlanName, candidateIdx, spellCard.IsFinisher),
                        out _, out _, out int firstCastableTurn, out _, out _);
                    if (castable && firstCastableTurn <= turn)
                    {
                        coveredTurns++;
                        break;
                    }
                }
            }

            coveredTurnSum += coveredTurns;
        }

        return coveredTurnSum / trials;
    }

    // Builds one representative plan-presence opener: tallies the kept hand's composition (lands, distinct
    // land colors, ramp pieces, other cards) and attributes the plan to the first plan card the hand could
    // cast on curve. A no-plan hand (hasPlan == false) carries an empty plan name — the display renders it
    // as "no castable plan by its curve turn" rather than naming a card.
    private static OpeningHandSample BuildPlanOpenerSample(
        IReadOnlyList<LibraryCard> library,
        int[] shuffled,
        bool[] active,
        int handCount,
        int keptSize,
        bool hasPlan,
        string planName,
        int planTurn,
        KeepShape keepShape,
        bool shapeGateActive)
    {
        (int lands, int ramp, int other, int colors) = TallyHandComposition(library, shuffled, active, handCount);

        return new OpeningHandSample
        {
            Lands = lands,
            Colors = colors,
            RampPieces = ramp,
            OtherCards = other,
            KeptCards = keptSize,
            Decision = DecisionLabel(keptSize),
            TrackedSpellName = hasPlan ? planName : string.Empty,
            TrackedOnCurveTurn = hasPlan ? planTurn : 0,
            OnCurveCastable = hasPlan,
            HasPlan = hasPlan,
            ShapeLabel = shapeGateActive ? KeepShapeLabel(keepShape) : string.Empty,
        };
    }

    // Tallies an opener's composition over the first <paramref name="handCount"/> cards of the shuffled
    // prefix: lands, ramp pieces, everything else, and the distinct colors the kept lands can tap. An
    // inactive partial source counts as inert (not a land / not ramp). Shared by the per-spell opener
    // stash and the plan-presence opener sample so the two reads can never disagree on composition.
    private static (int Lands, int Ramp, int Other, int Colors) TallyHandComposition(
        IReadOnlyList<LibraryCard> library, int[] shuffled, bool[] active, int handCount)
    {
        int lands = 0, ramp = 0, other = 0, landColorMask = 0;
        for (int i = 0; i < handCount; i++)
        {
            int idx = shuffled[i];
            LibraryCard card = library[idx];
            if (active[idx] && card.IsLand)
            {
                lands++;
                landColorMask |= card.ColorMask;
            }
            else if (active[idx] && card.Kind == CardKind.Ramp)
            {
                ramp++;
            }
            else
            {
                other++;
            }
        }

        return (lands, ramp, other, CountColors(landColorMask));
    }

    // The London-mulligan decision label for a kept hand size, shared by every opener producer so the
    // 7 / 6 / 5 wording stays in one place.
    private static string DecisionLabel(int keptSize) => keptSize switch
    {
        7 => "keep 7",
        6 => "mulligan to 6",
        5 => "mulligan to 5",
        _ => string.Empty,
    };

    // Payoff-coverage bands — the headline read. Calibrated to a 6-deck real spread where payoff%
    // split cleanly (payoff-driven ~30, midrange ~13–15, combo/control ~3–6). Leads because the
    // composite PlanPresenceBand below saturates high (77–92% across the same decks) and cannot
    // discriminate. A combo deck reading low here is a correct profile signal, not a defect — its
    // closer is the combo (tutor-combo role), surfaced in the secondary role breakdown.
    private static string PlanPayoffBand(int payoffPercent) => payoffPercent switch
    {
        >= 20 => "high",
        >= 10 => "medium",
        _ => "low",
    };

    // Composite "any win-directed card" band. Retained as the secondary signal; saturates high on
    // real decks, which is why PlanPayoffBand leads. Single golden-tested mapping.
    private static string PlanPresenceBand(int percent) => percent switch
    {
        >= 65 => "high",
        >= 40 => "medium",
        _ => "low",
    };

    private static string KeepableBand(int percent) => percent switch
    {
        >= 85 => "high",
        >= 70 => "medium",
        _ => "low",
    };

    private static KeepShape WinningKeepShape(bool shapeExplosive, bool shapeEngine, bool shapeBridge)
    {
        if (shapeExplosive)
        {
            return KeepShape.Explosive;
        }

        if (shapeEngine)
        {
            return KeepShape.Engine;
        }

        return shapeBridge ? KeepShape.Bridge : KeepShape.None;
    }

    private static string KeepShapeLabel(KeepShape keepShape) => keepShape switch
    {
        KeepShape.Explosive => "explosive keep",
        KeepShape.Engine => "engine keep",
        KeepShape.Bridge => "bridge keep",
        _ => $"no plan by turn {CedhMulliganCalibration.RepresentativeLineTurnCap} - mulligan",
    };

    private static List<LibraryCard> BuildLibrary(
        ManabaseDeck deck,
        int librarySize,
        bool useManaQuantity,
        bool gateRampOnCastable,
        bool ritualBurst,
        bool colorlessSnow,
        string? excludeSourceName,
        bool includeInteractionSpellCards = false,
        bool includeCurveCoverageSpellCards = false)
    {
        var cards = new List<LibraryCard>(librarySize);

        // Map non-land sources (rocks/dorks/granted) to their deploy cost via the matching
        // IsManaSource spell (a rock/dork is BOTH a non-land source AND a flagged spell). Granted
        // sources ("X (granted)") have no spell row — treat them as turn-2 conditional ramp.
        var rampCostByName = deck.Spells
            .Where(s => s.IsManaSource)
            .GroupBy(s => s.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().ManaValue, StringComparer.Ordinal);

        // P4 gated-ramp: the colored pip requirement to CAST each ramp piece, keyed by name. Built only
        // when the gate is on. A rock/dork has an IsManaSource spell row; a modeled land-ramp source
        // (Cultivate) has a normal spell row by the same name. Missing/unmatched names → no colored
        // requirement (treated as colorless ramp), so the gate degrades to the generic-mana check.
        Dictionary<string, (int Bit, int Count)[]>? rampPipsByName = gateRampOnCastable
            ? deck.Spells
                .GroupBy(s => s.Name, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => PipArray(g.First(), colorlessSnow), StringComparer.Ordinal)
            : null;

        List<OneShotMana>? rituals = ritualBurst ? [.. deck.OneShots] : null;
        bool needsCreatures = rituals?.Any(ritual => ritual.Condition is
            OneShotManaCondition.SacrificeCreature or OneShotManaCondition.CreatureCardsInGraveyard) == true;
        var creatureFillers = new List<(SpellRequirement Spell, int Copies)>();
        var creatureSources = (needsCreatures
                ? deck.Spells.Where(spell => spell.IsManaSource && IsRitualCreature(spell))
                : Enumerable.Empty<SpellRequirement>())
            .ToLookup(spell => spell.Name, StringComparer.Ordinal);
        var variableCreatureSources = (needsCreatures
                ? deck.VariableCostRitualCreatures
                : Enumerable.Empty<SpellRequirement>())
            .ToLookup(creature => creature.Name, StringComparer.Ordinal);

        // Source modeling distinguishes DEPLOYABLE ramp from ENABLER-CONDITIONAL granted sources:
        //  * Deployable ramp (rocks, dorks, MDFC backs, fast mana) and discounted lands (basic-fetch)
        //    enter at FULL value — one card, activation 1.0. They are cards you draw and play, and the
        //    sim already models their friction via deploy cost + online-turn timing; the analytic
        //    0.75/0.5/0.67 weight is a PROXY for that same friction (it feeds the color-counting math),
        //    so applying it again here as activation would double-discount.
        //  * Enabler-conditional granted sources (IsConditional: the 0.25 any-color sources from
        //    Cryptolith Rite / Relic of Legends) keep a per-trial Bernoulli roll at their weight, because
        //    their production really is speculative (granter alive AND creature survives) and modeling the
        //    enabler fully is out of scope. Their whole part becomes full copies and any leftover fraction
        //    becomes ONE partial card carrying that fraction as its activation probability, so a 0.25
        //    source produces mana in ~25% of games (E[copies] = weight).
        AddSourcesAsCards(deck, cards, rampCostByName, rampPipsByName, useManaQuantity, colorlessSnow,
            excludeSourceName, creatureSources, variableCreatureSources);

        // Plan-presence: place win-directed spells as IDENTIFIABLE (still mana-inert) filler so
        // SimulatePlanPresence can find them in a simulated hand and test their on-curve castability.
        // They take filler slots that would otherwise be anonymous, so the library size and every draw
        // probability are unchanged; and because all filler is interchangeable to the per-spell sims (no
        // mana, not a source), tagging them leaves those results byte-identical.
        foreach (SpellRequirement spell in deck.Spells)
        {
            if (cards.Count >= librarySize)
            {
                break;
            }

            if (spell.IsManaSource || spell.IsCommander)
            {
                continue;
            }

            bool isRitualCreature = needsCreatures && IsRitualCreature(spell);
            bool tagSpell = includeCurveCoverageSpellCards || spell.PlanRoles != PlanRole.None
                || (includeInteractionSpellCards && spell.IsInteractionSpell);
            if (isRitualCreature)
            {
                int extraCopies = spell.Quantity - (tagSpell ? 1 : 0);
                creatureFillers.Add((spell, extraCopies));
            }

            if (!tagSpell)
            {
                continue;
            }

            // Curve and plan tracking already reserve a slot for this physical spell.
            if (rituals is not null)
            {
                int ritualIndex = rituals.FindIndex(ritual => ritual.Condition != OneShotManaCondition.None
                    && string.Equals(ritual.Name, spell.Name, StringComparison.Ordinal));
                if (ritualIndex >= 0)
                {
                    cards.Add(BuildRitualCard(rituals[ritualIndex], spell));
                    rituals.RemoveAt(ritualIndex);
                    continue;
                }
            }

            cards.Add(new LibraryCard(
                CardKind.Filler, 0, 0, false,
                planRoles: spell.PlanRoles,
                isInteractionSpell: spell.IsInteractionSpell,
                planManaValue: Math.Max(1, spell.ManaValue),
                planPips: PipArray(spell, colorlessSnow),
                planName: spell.Name,
                creature: isRitualCreature ? spell : null,
                isFinisher: spell.IsFinisher));
        }

        if (rituals is not null)
        {
            foreach (OneShotMana oneShot in rituals)
            {
                if (cards.Count >= librarySize)
                {
                    break;
                }

                cards.Add(BuildRitualCard(oneShot));
            }
        }

        foreach (var creatures in variableCreatureSources)
        {
            // Source cards already contribute to the census; only the remaining copies use filler slots.
            int sourceCopies = cards.Count(card => card.Creature?.Name == creatures.Key);
            creatureFillers.Add((creatures.First(), creatures.Sum(creature => creature.Quantity) - sourceCopies));
        }

        foreach ((SpellRequirement creature, int copies) in creatureFillers)
        {
            for (int copy = 0; copy < copies && cards.Count < librarySize; copy++)
            {
                cards.Add(new LibraryCard(CardKind.Filler, 0, 0, false, creature: creature));
            }
        }

        // Pad/truncate to the real library size with anonymous filler so draw probabilities match the deck.
        for (int i = cards.Count; i < librarySize; i++)
        {
            cards.Add(new LibraryCard(CardKind.Filler, 0, 0, false));
        }

        if (cards.Count > librarySize)
        {
            cards.RemoveRange(librarySize, cards.Count - librarySize);
        }

        return cards;

        LibraryCard BuildRitualCard(OneShotMana ritual, SpellRequirement? spell = null) => new(
            CardKind.OneShotMana,
            ColorsToMask(ritual.ProducedColors),
            deployCost: 0,
            isLand: false,
            manaAmount: ritual.NetMana,
            planRoles: spell?.PlanRoles ?? PlanRole.None,
            isInteractionSpell: spell?.IsInteractionSpell == true,
            planManaValue: spell is null ? 0 : Math.Max(1, spell.ManaValue),
            planPips: spell is null ? null : PipArray(spell, colorlessSnow),
            planName: spell?.Name,
            oneShotOwnPips: PipArray(ritual.OwnPips, 0, 0, colorlessSnow),
            ritual: ritual,
            isFinisher: spell?.IsFinisher == true);
    }

    private static bool IsRitualCreature(SpellRequirement spell) =>
        !spell.IsCommander && spell.Kinds.HasFlag(SpellKinds.Creature);

    // P4 gated-ramp: extract a spell's colored pip requirement as (bit, count) pairs (colorless pips
    // excluded — only colored access gates a cast). Empty array means "colorless to cast".
    private static (int Bit, int Count)[] PipArray(SpellRequirement spell, bool colorlessSnow) =>
        PipArray(spell.Pips, spell.TrueColorlessPips, spell.SnowPips, colorlessSnow);

    // Same conversion for any pip dictionary (a spell's pips, or a ritual's OWN cost pips).
    private static (int Bit, int Count)[] PipArray(
        IReadOnlyDictionary<ManaColor, int> pips,
        int trueColorlessPips,
        int snowPips,
        bool colorlessSnow)
    {
        if (!colorlessSnow)
        {
            return pips
                .Where(p => p.Key != ManaColor.Colorless && p.Value > 0)
                .Select(p => (Bit: ColorBit(p.Key), Count: p.Value))
                .ToArray();
        }

        var coloredPips = pips
            .Where(p => p.Key != ManaColor.Colorless && p.Value > 0)
            .Select(p => (Bit: ColorBit(p.Key), Count: p.Value))
            .ToArray();
        if (trueColorlessPips == 0 && snowPips == 0)
        {
            return coloredPips;
        }

        int extra = (trueColorlessPips > 0 ? 1 : 0) + (snowPips > 0 ? 1 : 0);
        var req = new (int Bit, int Count)[coloredPips.Length + extra];
        Array.Copy(coloredPips, req, coloredPips.Length);
        int next = coloredPips.Length;
        if (trueColorlessPips > 0)
        {
            req[next++] = (TrueColorlessBit, trueColorlessPips);
        }

        if (snowPips > 0)
        {
            req[next] = (SnowBit, snowPips);
        }

        return req;
    }

    private static void AddSourcesAsCards(
        ManabaseDeck deck,
        List<LibraryCard> cards,
        IReadOnlyDictionary<string, int> rampCostByName,
        IReadOnlyDictionary<string, (int Bit, int Count)[]>? rampPipsByName,
        bool useManaQuantity,
        bool colorlessSnow,
        string? excludeSourceName,
        ILookup<string, SpellRequirement> creatureSources,
        ILookup<string, SpellRequirement> variableCreatureSources)
    {
        // 70-03b self-exclusion: when scoring a land-ramp spell's OWN row, the single physical copy is
        // the spell being cast, so it must not ALSO be drawable as a ramp source in the same game. Skip
        // ONE matching MODELED LAND-RAMP source (DeployCost set is the unique marker — rocks/dorks and
        // MDFC spell-back sources leave it null, so they are never excluded; off-path is byte-identical).
        bool excludedOne = false;

        foreach (ManaSource source in deck.Sources)
        {
            // Command-zone sources (a mana-producing commander, or the commander as a granted
            // any-color source) are NOT in the 99 — they must never be drawn into the library.
            // librarySize already excludes the commander count; including its source here would
            // both let the sim "draw" the commander and truncate a real card to make room.
            if (source.IsCommander)
            {
                continue;
            }

            if (!excludedOne && !source.IsLand && source.DeployCost is not null
                && excludeSourceName is not null
                && string.Equals(source.Name, excludeSourceName, StringComparison.Ordinal))
            {
                excludedOne = true;
                continue;
            }

            int mask = ColorsToMask(source, colorlessSnow);
            int countTypeMask = BasicTypeMask(source.CountTypeFilter);
            int basicTypeMask = BasicTypeMask(source);

            // MQ-02: how much mana the source makes per activation. Off → 1 (byte-identical to the
            // pre-MQ-02 sim). Conditional/granted sources always stay 1 (the Bernoulli roll gates a
            // single speculative unit).
            int amount = useManaQuantity && !source.IsConditional ? Math.Max(1, source.ManaAmount) : 1;
            bool unsupportedForHold = source.IsUnsupportedForAnswerHold || source.IsConditional
                || deck.RestrictedSourceLandNames.Contains(source.Name, StringComparer.OrdinalIgnoreCase);

            SpellRequirement? variableCreature = !source.IsConditional
                ? variableCreatureSources[source.Name].FirstOrDefault()
                : null;

            if (source.IsLand)
            {
                CardKind kind = source.CountCondition != CountConditionKind.None
                    ? CardKind.ConditionalCountLand
                    : source.EntersUntapped ? CardKind.UntappedLand : CardKind.TappedLand;
                // Lands are never conditional; a discounted basic-fetch is still a full card you draw.
                AddWeighted(
                    cards,
                    kind,
                    mask,
                    deployCost: 0,
                    source.Weight,
                    source.IsConditional,
                    amount,
                    countCondition: source.CountCondition,
                    countThreshold: source.CountThreshold,
                    countTypeMask: countTypeMask,
                    basicTypeMask: basicTypeMask,
                    rampPips: null,
                    interactionManaValue: source.InteractionManaValue,
                    creature: variableCreature, unsupportedForHold: unsupportedForHold);
                continue;
            }

            // Non-land source = ramp. Deploy cost from the matching mana-source spell; granted/unknown
            // sources default to turn-2 (a typical mana rock / dork comes online around then).
            string baseName = source.Name.EndsWith(" (granted)", StringComparison.Ordinal)
                ? source.Name[..^" (granted)".Length]
                : source.Name;
            // 70-03b: an explicit DeployCost wins (modeled land-ramp, which has no IsManaSource spell
            // row to key off); otherwise resolve from the matching mana-source spell, default turn-2.
            int deployCost = source.DeployCost
                ?? (rampCostByName.TryGetValue(baseName, out int mv) ? mv : 2);

            // P4 gated-ramp: the colored cost to cast THIS ramp piece (null when the gate is off, or
            // for a granted/unmatched source with no spell row → degrades to the generic-mana check).
            (int Bit, int Count)[]? rampPips = rampPipsByName is not null
                && rampPipsByName.TryGetValue(baseName, out (int Bit, int Count)[]? pips)
                ? pips
                : (rampPipsByName is not null ? Array.Empty<(int, int)>() : null);
            SpellRequirement? creature = variableCreature
                ?? (!source.IsConditional ? creatureSources[source.Name].FirstOrDefault() : null);
            AddWeighted(cards, CardKind.Ramp, mask, deployCost, source.Weight, source.IsConditional, amount,
                rampPips: rampPips, creature: creature, unsupportedForHold: unsupportedForHold);
        }
    }

    private static void AddWeighted(
        List<LibraryCard> cards,
        CardKind kind,
        int mask,
        int deployCost,
        double weight,
        bool isConditional,
        int amount,
        (int Bit, int Count)[]? rampPips = null,
        CountConditionKind countCondition = CountConditionKind.None,
        int countThreshold = 0,
        int countTypeMask = 0,
        int basicTypeMask = 0,
        int? interactionManaValue = null,
        SpellRequirement? creature = null,
        bool unsupportedForHold = false)
    {
        bool isLand = kind is CardKind.UntappedLand or CardKind.TappedLand or CardKind.ConditionalCountLand;
        LibraryCard Build(double activationWeight = 1.0) => new(
            kind,
            mask,
            deployCost,
            isLand,
            activationWeight: activationWeight,
            manaAmount: amount,
            countCondition: countCondition,
            countThreshold: countThreshold,
            countTypeMask: countTypeMask,
            basicTypeMask: basicTypeMask,
            rampPips: rampPips,
            isInteractionSpell: interactionManaValue.HasValue,
            planManaValue: interactionManaValue.GetValueOrDefault(),
            creature: creature)
        {
            IsUnsupportedForAnswerHold = unsupportedForHold,
        };

        if (!isConditional)
        {
            // DEPLOYABLE ramp / discounted land: a card you DRAW and PLAY. It enters the sim at FULL
            // value (one card, activation 1.0). The analytic sub-1 weight (rock 0.75, dork 0.5, fetch
            // 0.67) is a PROXY for deploy-cost + summoning-sickness friction that the sim
            // ALREADY models explicitly (DeployCost from MV, online-next-turn). Re-applying the weight as
            // a Bernoulli activation here would double-discount and pull cast % ~5-7 pts under Snail. A
            // drawn-and-cast Sol Ring is a full mana source. (Each card is one physical copy; MQ-02
            // gives it amount mana, all of one chosen color.)
            cards.Add(Build());
            return;
        }

        // ENABLER-CONDITIONAL granted source (IsConditional): genuinely speculative (granter on board AND
        // creature survives), so keep the per-trial Bernoulli activation at its weight. The whole part
        // becomes full copies; any leftover fraction becomes ONE partial card carrying that fraction as
        // its activation probability (rolled in SimulateGame). A lone 0.25 source contributes mana in
        // ~25% of trials instead of rounding to zero copies. E[copies] = whole + frac = weight.
        int whole = (int)Math.Floor(weight);
        for (int i = 0; i < whole; i++)
        {
            cards.Add(Build());
        }

        double frac = weight - whole;
        if (frac > 1e-9)
        {
            cards.Add(Build(frac));
        }
    }

    private static int ColorsToMask(IReadOnlyList<ManaColor> colors)
    {
        int mask = 0;
        foreach (ManaColor c in colors)
        {
            mask |= ColorBit(c);
        }

        return mask;
    }

    private static int ColorsToMask(ManaSource source, bool colorlessSnow)
    {
        int mask = ColorsToMask(source.Produces);
        if (!colorlessSnow)
        {
            return mask;
        }

        if (source.ProducesColorless)
        {
            mask |= TrueColorlessBit;
        }

        if (source.IsSnow)
        {
            mask |= SnowBit;
        }

        return mask;
    }

    private static int BasicTypeMask(IReadOnlyList<string> types)
    {
        int mask = 0;
        foreach (string type in types)
        {
            mask |= BasicTypeBit(type);
        }

        return mask;
    }

    private static int BasicTypeMask(ManaSource source)
    {
        int mask = BasicTypeMask(source.CountTypeFilter);
        if (mask != 0)
        {
            return mask;
        }

        // Simulator-only approximation for plan 02's in-trial ELD tag: monocolor land sources carry the
        // corresponding single basic type; multi-color and colorless lands remain untyped unless the
        // classifier already supplied an explicit CountTypeFilter. This keeps the tag conservative on the
        // flag-off path and avoids inventing typed-nonbasic data not present on ManaSource.
        if (source.Produces.Count == 1)
        {
            ManaColor color = source.Produces[0];
            foreach ((string type, ManaColor basicColor) in ManabaseClassifier.BasicLandColors)
            {
                if (basicColor == color)
                {
                    mask |= BasicTypeBit(type);
                    break;
                }
            }
        }

        return mask;
    }

    // ---- one game -------------------------------------------------------------------------

    // Why: per-call scratch buffers are reused across trials, never shared across requests or threads.
    private sealed class GameScratch
    {
        public List<PlayedLand> LandsOnBoard { get; } = new(16);

        public List<int> Hand { get; } = new(24);

        public List<PlayedRamp> RampOnBoard { get; } = new(8);

        public List<(int Mask, int Amount)> RitualGate { get; } = new(20);

        public List<(int Mask, int Amount)> RitualBursts { get; } = new(8);
    }

    // Plays out turns 1..(turn+grace), drawing every turn (Commander is multiplayer, so the starting
    // player draws on turn 1 too). Returns true if the spell becomes castable on the
    // effective turn OR within the grace window after it. The grace window tracks Snail/Karsten,
    // whose "cast rate" is not strict-on-curve but tolerates a short delay (a player happily casts a
    // 6-drop on turn 7-8). Out-params attribute the LAST turn's failure to mana vs color coverage.
    private static bool SimulateGame(
        IReadOnlyList<LibraryCard> library,
        int[] shuffled,
        bool[] active,
        int handCount,
        int turn,
        int effectiveCost,
        (int Bit, int Count)[] pipReq,
        List<(int Mask, int Amount)> availableColors,
        List<(int Mask, int Amount)>? byTurn3Colors,
        List<int> onlineLandMasks,
        GameScratch gameScratch,
        bool gateRampOnCastable,
        bool ritualBurst,
        (string? Name, int Index, bool IsFinisher) target,
        out bool manaShort,
        out bool colorShort,
        out int firstCastableTurn,
        out bool hadUntappedT1,
        out bool hadByTurn3Holdable)
        => SimulateGame(
            library, shuffled, active, handCount, turn, effectiveCost, pipReq, availableColors, byTurn3Colors, onlineLandMasks, gameScratch,
            gateRampOnCastable, ritualBurst, target, trackEarlyCast: false, out manaShort, out colorShort, out firstCastableTurn,
            out _, out hadUntappedT1, out hadByTurn3Holdable);

    private static bool SimulateGame(
        IReadOnlyList<LibraryCard> library,
        int[] shuffled,
        bool[] active,
        int handCount,
        int turn,
        int effectiveCost,
        (int Bit, int Count)[] pipReq,
        List<(int Mask, int Amount)> availableColors,
        List<(int Mask, int Amount)>? byTurn3Colors,
        List<int> onlineLandMasks,
        GameScratch gameScratch,
        bool gateRampOnCastable,
        bool ritualBurst,
        (string? Name, int Index, bool IsFinisher) target,
        bool trackEarlyCast,
        out bool manaShort,
        out bool colorShort,
        out int firstCastableTurn,
        out int firstEarlyCastableTurn,
        out bool hadUntappedT1,
        out bool hadByTurn3Holdable,
        int? commanderDeadline = null,
        AnswerHoldGoal? holdGoal = null)
    {
        manaShort = false;
        colorShort = false;
        hadUntappedT1 = false;
        hadByTurn3Holdable = false;
        firstEarlyCastableTurn = 0;

        // Snail's metric forgives a short delay; lower drops get a slightly wider window (a 1-drop is
        // rarely cast exactly on turn 1, but a player will still happily cast it on turn 2-3). The
        // window shrinks with the curve so a 6-drop isn't credited for casting on turn 10.
        int lastTurn = commanderDeadline ?? turn + GraceWindow(turn);

        // Default: never castable within the grace window → cap the "first castable" at one turn past
        // the last simulated turn, so the delay metric is bounded (not implementation-dependent).
        firstCastableTurn = commanderDeadline.HasValue ? 0 : lastTurn + 1;

        // Hand = first handCount indices of the shuffled library; library draw pointer follows.
        int drawPtr = handCount;

        // Track our board: each land is (color mask, the turn it first produces mana). An untapped land
        // is online the turn it is played; an ETB-tapped land is online only NEXT turn — so it must NOT
        // count toward this turn's mana or color access. We model this exactly like ramp's OnlineTurn
        // (FINDING-1 HIGH): tapped lands previously inflated both the mana count and color coverage the
        // turn they entered.
        // Why: reset board and hand storage between trials without allocating new lists.
        List<PlayedLand> landsOnBoard = gameScratch.LandsOnBoard;
        landsOnBoard.Clear();

        // Working hand as a list of library indices.
        List<int> hand = gameScratch.Hand;
        hand.Clear();
        for (int i = 0; i < handCount; i++)
        {
            hand.Add(shuffled[i]);
        }

        // Ramp deployed this turn that comes online NEXT turn (cost > 0); 0-cost is same-turn.
        // We just re-scan the board each turn for simplicity (turn counts are tiny). Amount is the
        // mana it makes once online (MQ-02): 1 unless the mana-quantity flag is on.
        List<PlayedRamp> rampOnBoard = gameScratch.RampOnBoard;
        rampOnBoard.Clear();

        for (int currentTurn = 1; currentTurn <= lastTurn; currentTurn++)
        {
            // Draw for the turn — including turn 1. Commander is multiplayer, so the "player on
            // the play skips their first draw" rule (CR 103.8a) never applies here — it is a
            // two-player-only rule. Every player, including the one who goes first, draws on their
            // first turn, so by turn N a card has seen 7 + N cards.
            if (drawPtr < library.Count)
            {
                hand.Add(shuffled[drawPtr++]);
            }

            int handSizeBeforePlaying = hand.Count;

            // Play one land this turn: prefer an untapped land that adds a still-missing color THIS turn,
            // then any untapped land, then a tapped land (it won't help this turn but builds the board).
            // A tapped land played this turn enters with OnlineTurn = currentTurn + 1, so it contributes
            // nothing until next turn (FINDING-1 HIGH). On a slack turn before the cast turn, a tapped
            // fixer is preferred over a color-useless untapped land (M2) — the ETB-tapped delay is free
            // when we are not casting this turn.
            PlayOneLand(library, active, hand, landsOnBoard, onlineLandMasks, currentTurn, turn, pipReq);

            // Online lands for this turn: only those whose online-turn has arrived (masks only, for
            // the "still-missing color" check; mana quantity is summed separately below).
            onlineLandMasks.Clear();
            foreach (PlayedLand land in landsOnBoard)
            {
                if (land.OnlineTurn <= currentTurn)
                {
                    onlineLandMasks.Add(land.Mask);
                }
            }

            // Deploy one affordable ramp piece if we still need more mana to reach the spell's cost.
            // Stopping once we can already make the cost prevents runaway over-ramping. 0-cost ramp is
            // same-turn; else next turn. Affordability counts only mana online THIS turn — summing each
            // source's amount (MQ-02): a Sol Ring online contributes 2 toward the cost, not 1.
            //
            // DEPLOY-FRICTION (debug session manabase-too-optimistic, the real P4 fix): the mana spent
            // PLAYING the ramp piece is a real cost. Casting a {2} Signet on turn 2 taps two lands, and
            // those two mana are then NOT available for the payoff spell that same turn — the rock only
            // comes online NEXT turn (its output is already deferred via OnlineTurn). The pre-fix model
            // deployed ramp for free: it added the rock's future mana yet still let the full board pay
            // the payoff this turn, double-counting the deploy turn (~7 pts of over-optimism on the
            // Avatar fixture). TryDeployRamp now returns the cost it spent; we reserve exactly that much
            // generic capacity out of THIS turn's sources before testing the payoff. 0-cost fast mana
            // (Lotus Petal / Mox) reserves nothing and stays genuinely same-turn. This also caps the
            // realistic deploy rate: with only N mana online you cannot play a rock costing more than N.
            int rampSpentThisTurn = 0;
            int availableNow = OnlineMana(landsOnBoard, rampOnBoard, currentTurn);
            if (availableNow < effectiveCost)
            {
                // P4 gated-ramp (kept as a correctness sub-improvement, also tied to land-ramp-sim):
                // when the gate is on, rebuild the board's online sources as (mask, amount) so
                // TryDeployRamp can verify the ramp's OWN colored cost is payable before crediting it.
                // Skipped (null) when the gate is off → legacy generic-mana check.
                List<(int Mask, int Amount)>? onlineForRamp = null;
                if (gateRampOnCastable)
                {
                    onlineForRamp = availableColors;
                    onlineForRamp.Clear();
                    foreach (PlayedLand land in landsOnBoard)
                    {
                        if (land.OnlineTurn <= currentTurn)
                        {
                            onlineForRamp.Add((land.Mask, land.Amount));
                        }
                    }

                    foreach (PlayedRamp r in rampOnBoard)
                    {
                        if (r.OnlineTurn <= currentTurn)
                        {
                            onlineForRamp.Add((r.Mask, r.Amount));
                        }
                    }
                }

                bool unsupportedRampPayment = holdGoal is not null
                    && (landsOnBoard.Any(source => source.OnlineTurn <= currentTurn && source.IsUnsupportedForAnswerHold)
                        || rampOnBoard.Any(source => source.OnlineTurn <= currentTurn && source.IsUnsupportedForAnswerHold));
                rampSpentThisTurn = TryDeployRamp(library, active, hand, rampOnBoard, availableNow, currentTurn, onlineForRamp,
                    unsupportedRampPayment);
            }

            // TAP-02 (color-matched, overridden 2026-06-28 after Codex review): record whether any
            // mana source online on turn 1 can produce an untapped source of a NEEDED COLOR on turn 1
            // (colorless spells accept any source). An untapped land played T1 (OnlineTurn == 1) or
            // 0-cost fast mana deployed T1 qualifies only when its color mask intersects the spell's
            // needed colors. A 1-bit observation inside the existing loop (no second sim, no RNG draw,
            // so determinism is preserved). Evaluated BEFORE the on-curve early-continue so it is
            // always set on turn 1 regardless of the spell's effective turn.
            if (currentTurn == 1)
            {
                hadUntappedT1 = HasColorMatchedUntappedT1(landsOnBoard, rampOnBoard, pipReq);
            }

            // cEDH interaction-lens seed: independently of the spell's own on-curve turn, record whether
            // the board could hold this spell up from untapped/online sources on ANY of turns 1-3. Build
            // a mirrored online-source view here instead of reusing availableColors: that list is only
            // rebuilt after the early-continue below, so sharing it would leave turns 1-3 stale/unset for
            // spells whose effective turn is later than 3.
            if (!hadByTurn3Holdable && currentTurn <= 3 && byTurn3Colors is not null)
            {
                BuildOnlineSourceView(landsOnBoard, rampOnBoard, currentTurn, byTurn3Colors);
                hadByTurn3Holdable = ColorsCoverable(byTurn3Colors, pipReq, effectiveCost);
                if (hadByTurn3Holdable && trackEarlyCast && firstEarlyCastableTurn == 0 && currentTurn < turn)
                {
                    firstEarlyCastableTurn = currentTurn;
                }
            }

            // Early-cast observation (commander rows): turns 1-3 reuse the by-turn-3 solve above, so no
            // duplicate coverage run happens in the hot loop there. In the tracking call site byTurn3Colors
            // is always non-null and both observations start at turn 1, so any first success on turn <= 3
            // is caught by the piggyback; this standalone block only matters for turns 4+.
            if (trackEarlyCast && firstEarlyCastableTurn == 0 && currentTurn < turn && (currentTurn > 3 || byTurn3Colors is null))
            {
                BuildOnlineSourceView(landsOnBoard, rampOnBoard, currentTurn, availableColors);
                if (ColorsCoverable(availableColors, pipReq, effectiveCost))
                {
                    firstEarlyCastableTurn = currentTurn;
                }
            }

            // Legacy rows test from the effective turn. Deadline goals try the full payment on every turn.
            if (commanderDeadline is null && currentTurn < turn)
            {
                continue;
            }

            // Rebuild the online sources as (mask, amount) capacity records — lands plus ramp that is
            // online this turn (re-read AFTER the ramp deploy so 0-cost same-turn ramp counts).
            BuildOnlineSourceView(landsOnBoard, rampOnBoard, currentTurn, availableColors);

            // DEPLOY-FRICTION (land-ramp-sim on): reserve the mana we just spent playing a ramp piece, so
            // the payoff spell cannot also use it this turn. Why: this reserve is the guard that stops a
            // same-turn ritual burst from reusing the ramp's deploy mana after the board view is rebuilt.
            // We tap the LEAST color-flexible sources first (mirrors real play — pay generic with the lands
            // that least restrict your colored access), so the reserve never wrongly steals a scarce color
            // the payoff still needs. Gated on the flag so the flag-OFF path is byte-identical; no-op when
            // nothing was deployed (rampSpentThisTurn == 0) and for 0-cost fast mana (it reserves nothing).
            if (gateRampOnCastable && rampSpentThisTurn > 0)
            {
                ReserveGenericForRamp(availableColors, rampSpentThisTurn);
            }

            // Ritual burst (one-shot mana): on the cast-attempt turn, a ritual in hand fires IF the board
            // (post-ramp-reserve) can pay its OWN cost, adding its NET mana/colors to THIS turn's pool for THIS
            // attempt only (availableColors is rebuilt each turn, so nothing persists — a ritual is never a
            // standing source, never added to rampOnBoard). Chain guard: own costs are gated against a DEPLETING
            // snapshot of the base pool, so a ritual's own output can never pay for another ritual, and two
            // rituals cannot both spend the same single source. Flag-off skips this entirely (byte-identical).
            if (ritualBurst)
            {
                ApplyRitualBurst(library, hand, shuffled.AsSpan(0, drawPtr), target,
                    currentTurn, landsOnBoard.Count, availableColors, gameScratch);
            }

            manaShort = TotalMana(availableColors) < effectiveCost;
            // A multicolor source can pay up to its amount in pips, all of one chosen color.
            colorShort = !manaShort && !ColorsCoverable(availableColors, pipReq, effectiveCost);
            if (!manaShort && !colorShort)
            {
                holdGoal?.ObserveFirstCast(library, hand, landsOnBoard, rampOnBoard, currentTurn);
                firstCastableTurn = currentTurn;
                return true;
            }

            // Once the library and board stop changing, only the creature eligibility used
            // by rituals can increase. Skip to the next threshold instead of replaying the same pool.
            if (commanderDeadline.HasValue && drawPtr == library.Count && hand.Count == handSizeBeforePlaying)
            {
                int nextCreatureManaValue = ritualBurst
                    ? NextRitualCreatureManaValue(library, currentTurn, lastTurn)
                    : lastTurn;
                if (nextCreatureManaValue == lastTurn)
                {
                    break;
                }

                // The loop increment moves to the first turn where this creature is eligible.
                currentTurn = nextCreatureManaValue;
            }
        }

        return false;
    }

    // Grace turns granted past the on-curve turn: a uniform +1 ("castable on its turn, or one turn
    // late"). This matches the 17Lands manabase-evaluator convention (strict on-curve, +1 tolerance at
    // most) rather than the old 3/2/1 window, which credited a 1-2 drop as "on curve" up to THREE turns
    // late and let the deploy-friction delay of a self-cast ramp piece (debug session
    // manabase-too-optimistic) be silently forgiven — masking the ramp over-credit it was meant to
    // correct. With +1 the Avatar fixture lands at its honest headline and its weakest color reads White
    // (matching the independent community manabase calculator baseline) instead of Blue.
    private static int GraceWindow(int turn) => 1;

    private static void PlayOneLand(
        IReadOnlyList<LibraryCard> library,
        bool[] active,
        List<int> hand,
        List<PlayedLand> landsOnBoard,
        List<int> scratchOnlineMasks,
        int currentTurn,
        int turn,
        (int Bit, int Count)[] pipReq)
    {
        // Colors a still-missing pip needs, judged only against lands ALREADY online (a land that
        // entered tapped last turn but is online now counts; one that enters tapped THIS turn does not
        // help this turn, so picking it to "complete a missing color" would be a lie — FINDING-1 HIGH).
        scratchOnlineMasks.Clear();
        foreach (PlayedLand land in landsOnBoard)
        {
            if (land.OnlineTurn <= currentTurn)
            {
                scratchOnlineMasks.Add(land.Mask);
            }
        }

        int neededColors = MissingColorMask(scratchOnlineMasks, pipReq);

        int bestUntappedNeeded = -1;
        int bestUntappedAny = -1;
        int bestTapped = -1;
        int bestTappedNeeded = -1;

        for (int h = 0; h < hand.Count; h++)
        {
            // An inactive partial source is a dead card this game — skip it as a land (FINDING-2).
            if (!active[hand[h]])
            {
                continue;
            }

            LibraryCard card = library[hand[h]];
            bool entersUntappedNow = card.Kind switch
            {
                CardKind.UntappedLand => true,
                CardKind.TappedLand => false,
                CardKind.ConditionalCountLand => ResolveLandOnlineTurn(card, landsOnBoard, currentTurn) == currentTurn,
                _ => false,
            };

            if (entersUntappedNow)
            {
                if (bestUntappedAny < 0)
                {
                    bestUntappedAny = h;
                }

                // Only an untapped land can complete a missing color THIS turn; a tapped land can't.
                if (bestUntappedNeeded < 0 && (card.ColorMask & neededColors) != 0)
                {
                    bestUntappedNeeded = h;
                }
            }
            else if (card.Kind == CardKind.TappedLand || card.Kind == CardKind.ConditionalCountLand)
            {
                if (bestTapped < 0)
                {
                    bestTapped = h;
                }

                // A tapped land that adds a still-missing color: useless THIS turn, but online next
                // turn — worth developing on a slack turn (M2).
                if (bestTappedNeeded < 0 && (card.ColorMask & neededColors) != 0)
                {
                    bestTappedNeeded = h;
                }
            }
        }

        // M2: before the cast turn, prefer a tapped fixer that adds a needed color the best untapped
        // candidate cannot supply. Count-aware needs can mark the untapped land as needed for a repeat
        // pip even when the tapped fixer is the only way to add a new color. Playing the fixer now
        // brings it online next turn, when the untapped land can still contribute immediately. With no
        // untapped needed land, any tapped fixer that adds a needed color takes priority. On the cast
        // turn, only an untapped land can supply mana immediately.
        //
        // Deliberate approximation: this does not look ahead to ramp. In the rare shape where the
        // color-useless untapped land would let a ramp piece deploy THIS turn (online by the cast turn),
        // developing the tapped fixer instead defers that ramp by a turn — the untapped land stays in
        // hand and is simply played next turn. A full land/ramp co-sequencing lookahead is out of scope
        // for this per-turn greedy step; the calibration decks confirm the heuristic does not over-
        // correct (only the tapland-heavy 'army now' fixture shifts band, in the correct direction).
        int pick = bestUntappedNeeded >= 0 ? bestUntappedNeeded
            : bestUntappedAny >= 0 ? bestUntappedAny
            : bestTapped;
        if (currentTurn < turn && bestTappedNeeded >= 0)
        {
            int fixerColors = bestUntappedNeeded >= 0
                ? neededColors & ~library[hand[bestUntappedNeeded]].ColorMask
                : neededColors;
            for (int h = bestTappedNeeded; fixerColors != 0 && h < hand.Count; h++)
            {
                int index = hand[h];
                LibraryCard card = library[index];
                if (active[index] && (card.ColorMask & fixerColors) != 0
                    && ResolveLandOnlineTurn(card, landsOnBoard, currentTurn) > currentTurn)
                {
                    pick = h;
                    break;
                }
            }
        }

        if (pick < 0)
        {
            return; // no land to play this turn
        }

        LibraryCard played = library[hand[pick]];

        int onlineTurn = ResolveLandOnlineTurn(played, landsOnBoard, currentTurn);
        landsOnBoard.Add(new PlayedLand(played.ColorMask, onlineTurn, played.ManaAmount, played.BasicTypeMask,
            played.IsUnsupportedForAnswerHold));
        hand.RemoveAt(pick);
    }

    // Deploys at most one affordable ramp piece this turn. Returns the deploy cost actually spent (0 if
    // nothing was deployed) so the caller can charge that mana against THIS turn's payoff (deploy
    // friction). 0-cost fast mana returns 0 — genuinely free this turn.
    private static int TryDeployRamp(
        IReadOnlyList<LibraryCard> library,
        bool[] active,
        List<int> hand,
        List<PlayedRamp> rampOnBoard,
        int availableNow,
        int currentTurn,
        List<(int Mask, int Amount)>? onlineForRamp,
        bool unsupportedRampPayment)
    {
        // Prefer the cheapest affordable ramp piece in hand (gets online soonest / frees mana).
        int bestHandIdx = -1;
        int bestCost = int.MaxValue;
        for (int h = 0; h < hand.Count; h++)
        {
            // An inactive partial ramp source is dead this game — skip it (FINDING-2).
            if (!active[hand[h]])
            {
                continue;
            }

            LibraryCard card = library[hand[h]];
            if (card.Kind != CardKind.Ramp)
            {
                continue;
            }

            // P4 gated-ramp: a ramp piece is castable only when its DEPLOY COST is affordable AND
            // (when the gate is on) the board's online sources can also pay its OWN COLORED cost. An
            // un-castable-by-color ramp is NOT credited — it mirrors 17Lands (credit a ramp source only
            // once the ramp itself was castable). RampPips is null when the gate is off → no color test.
            if (card.DeployCost > availableNow || card.DeployCost >= bestCost)
            {
                continue;
            }

            if (onlineForRamp is not null && card.RampPips is { Length: > 0 }
                && !ColorsCoverable(onlineForRamp, card.RampPips, card.DeployCost))
            {
                continue; // colored cost of the ramp itself not yet payable this turn
            }

            bestCost = card.DeployCost;
            bestHandIdx = h;
        }

        if (bestHandIdx < 0)
        {
            return 0;
        }

        LibraryCard ramp = library[hand[bestHandIdx]];
        // 0-cost fast mana is online the same turn; everything else next turn.
        int onlineTurn = ramp.DeployCost == 0 ? currentTurn : currentTurn + 1;
        rampOnBoard.Add(new PlayedRamp(ramp.ColorMask, ramp.DeployCost, onlineTurn, ramp.ManaAmount,
            ramp.IsUnsupportedForAnswerHold || (ramp.DeployCost > 0 && unsupportedRampPayment)));
        hand.RemoveAt(bestHandIdx);
        return ramp.DeployCost;
    }

    // DEPLOY-FRICTION reserve: subtract `cost` generic mana from this turn's online sources to model the
    // mana spent playing a ramp piece before any same-turn ritual burst is checked. Tap the LEAST color-
    // flexible sources first (fewest distinct colors, e.g. a mono/colorless land before a dual), so
    // paying generic for the rock never strips a scarce color the payoff still needs. Sources are reduced
    // in place (amount drained, dropped at 0).
    private static void ReserveGenericForRamp(List<(int Mask, int Amount)> sources, int cost)
    {
        while (cost > 0)
        {
            // Pick the live source with the FEWEST colors (ties: lowest capacity), so we spend the most
            // generic-only / least flexible mana first and keep flexible duals for colored pips.
            int pick = -1;
            int pickColors = int.MaxValue;
            int pickAmount = int.MaxValue;
            for (int s = 0; s < sources.Count; s++)
            {
                if (sources[s].Amount <= 0)
                {
                    continue;
                }

                int colors = PopCount(sources[s].Mask);
                if (colors < pickColors || (colors == pickColors && sources[s].Amount < pickAmount))
                {
                    pickColors = colors;
                    pickAmount = sources[s].Amount;
                    pick = s;
                }
            }

            if (pick < 0)
            {
                return; // no capacity left to reserve (shouldn't happen: cost <= availableNow)
            }

            (int Mask, int Amount) src = sources[pick];
            int take = Math.Min(cost, src.Amount);
            sources[pick] = (src.Mask, src.Amount - take);
            cost -= take;
        }

        // Drop fully-drained sources so neither the unit fast-path (which counts list entries against
        // effectiveCost) nor the MQ-02 DFS sees a zero-capacity ghost source.
        sources.RemoveAll(s => s.Amount <= 0);
    }

    private static int ResolveLandOnlineTurn(LibraryCard played, IReadOnlyList<PlayedLand> landsOnBoard, int currentTurn)
    {
        if (played.Kind == CardKind.TappedLand)
        {
            return currentTurn + 1;
        }

        if (played.Kind != CardKind.ConditionalCountLand)
        {
            return currentTurn;
        }

        bool untapped = ConditionalCountLandEntersUntapped(played, landsOnBoard);
        return untapped ? currentTurn : currentTurn + 1;
    }

    private static bool ConditionalCountLandEntersUntapped(LibraryCard played, IReadOnlyList<PlayedLand> landsOnBoard)
    {
        int count;
        if (played.CountCondition == CountConditionKind.EldThreshold)
        {
            count = 0;
            for (int i = 0; i < landsOnBoard.Count; i++)
            {
                if ((landsOnBoard[i].BasicTypeMask & played.CountTypeMask) != 0)
                {
                    count++;
                }
            }
        }
        else
        {
            count = landsOnBoard.Count;
        }

        return played.CountCondition switch
        {
            CountConditionKind.FastLand => count <= played.CountThreshold,
            CountConditionKind.SlowLand => count >= played.CountThreshold,
            CountConditionKind.EldThreshold => count >= played.CountThreshold,
            _ => true,
        };
    }

    private static int TotalPips((int Bit, int Count)[] pipReq)
    {
        int totalPips = 0;
        foreach (var pip in pipReq)
        {
            totalPips += pip.Count;
        }

        return totalPips;
    }

    private static void ExpandPipDemands((int Bit, int Count)[] pipReq, Span<int> demands)
    {
        int demandIndex = 0;
        foreach (var pip in pipReq)
        {
            if (pip.Count > 0)
            {
                demands.Slice(demandIndex, pip.Count).Fill(pip.Bit);
                demandIndex += pip.Count;
            }
        }
    }

    // A color is needed when adding one land of that color increases the maximum number of payable pips.
    // Each online land can pay one pip, so counting a dual land toward both colors overstates coverage.
    private static int MissingColorMask(List<int> landMasks, (int Bit, int Count)[] pipReq)
    {
        int totalPips = TotalPips(pipReq);

        if (totalPips == 0)
        {
            return 0;
        }

        int pipColors = 0;
        int positiveEntries = 0;
        long positivePips = 0;
        foreach (var pip in pipReq)
        {
            if (pip.Count > 0)
            {
                pipColors |= pip.Bit;
                positiveEntries++;
                positivePips += pip.Count;
            }
        }

        // Why: Land choice checks every turn of every trial, and most spells need only one color.
        // Use the shortcuts when the positive demands agree with the total used for matching.
        if (positivePips == totalPips)
        {
            if (landMasks.Count == 0)
            {
                return pipColors;
            }

            if (positiveEntries == 1)
            {
                int matchingLands = 0;
                foreach (int landMask in landMasks)
                {
                    if ((landMask & pipColors) != 0 && ++matchingLands == totalPips)
                    {
                        return 0;
                    }
                }

                return pipColors;
            }
        }

        int bufferLength = checked(totalPips * 3);
        Span<int> buffer = totalPips <= StackPipLimit ? stackalloc int[bufferLength] : new int[bufferLength];
        Span<int> demands = buffer[..totalPips];
        Span<int> assignedLandMasks = buffer.Slice(totalPips, totalPips);
        Span<int> candidateAssignments = buffer[(totalPips * 2)..];
        Span<bool> visited = totalPips <= StackPipLimit ? stackalloc bool[totalPips] : new bool[totalPips];
        assignedLandMasks.Clear();

        ExpandPipDemands(pipReq, demands);

        // Why: An augmenting path can move a dual land to another pip while keeping each land assigned at most once.
        int matchedPips = 0;
        foreach (int landMask in landMasks)
        {
            visited.Clear();
            if (TryMatchLandToPip(landMask, demands, assignedLandMasks, visited) && ++matchedPips == totalPips)
            {
                return 0;
            }
        }

        int missing = 0;
        // Starting from the baseline, adding one land can increase the matching by at most one pip.
        while (pipColors != 0)
        {
            int color = pipColors & -pipColors;
            pipColors ^= color;
            assignedLandMasks.CopyTo(candidateAssignments);
            visited.Clear();
            if (TryMatchLandToPip(color, demands, candidateAssignments, visited))
            {
                missing |= color;
            }
        }

        return missing;
    }

    private static bool TryMatchLandToPip(
        int landMask, ReadOnlySpan<int> demands, Span<int> assignedLandMasks, Span<bool> visited)
    {
        for (int pip = 0; pip < demands.Length; pip++)
        {
            if (visited[pip] || (landMask & demands[pip]) == 0)
            {
                continue;
            }

            visited[pip] = true;
            int assignedLandMask = assignedLandMasks[pip];
            if (assignedLandMask == 0 || TryMatchLandToPip(assignedLandMask, demands, assignedLandMasks, visited))
            {
                assignedLandMasks[pip] = landMask;
                return true;
            }
        }

        return false;
    }

    // Total mana online this turn (MQ-02): each source contributes its Amount, not 1.
    private static int OnlineMana(
        List<PlayedLand> lands,
        List<PlayedRamp> ramp,
        int currentTurn)
    {
        int mana = 0;
        foreach (PlayedLand l in lands)
        {
            if (l.OnlineTurn <= currentTurn)
            {
                mana += l.Amount;
            }
        }

        foreach (PlayedRamp r in ramp)
        {
            if (r.OnlineTurn <= currentTurn)
            {
                mana += r.Amount;
            }
        }

        return mana;
    }

    /// <summary>
    /// TAP-02 (color-matched): true when at least one online turn-1 source can produce a color the
    /// spell needs. Colorless spells (no colored pips) accept any online source. A 1-bit observation
    /// over existing board state — no RNG draw, so determinism is preserved.
    /// </summary>
    private static bool HasColorMatchedUntappedT1(
        List<PlayedLand> landsOnBoard,
        List<PlayedRamp> rampOnBoard,
        (int Bit, int Count)[] pipReq)
    {
        int neededMask = 0;
        foreach ((int Bit, int Count) pip in pipReq)
        {
            neededMask |= pip.Bit;
        }

        bool colorless = neededMask == 0;

        foreach (PlayedLand land in landsOnBoard)
        {
            if (land.OnlineTurn <= 1 && (colorless || (land.Mask & neededMask) != 0))
            {
                return true;
            }
        }

        foreach (PlayedRamp ramp in rampOnBoard)
        {
            if (ramp.OnlineTurn <= 1 && (colorless || (ramp.Mask & neededMask) != 0))
            {
                return true;
            }
        }

        return false;
    }

    private static void BuildOnlineSourceView(
        List<PlayedLand> landsOnBoard,
        List<PlayedRamp> rampOnBoard,
        int currentTurn,
        List<(int Mask, int Amount)> destination)
    {
        destination.Clear();
        foreach (PlayedLand land in landsOnBoard)
        {
            if (land.OnlineTurn <= currentTurn)
            {
                destination.Add((land.Mask, land.Amount));
            }
        }

        foreach (PlayedRamp ramp in rampOnBoard)
        {
            if (ramp.OnlineTurn <= currentTurn)
            {
                destination.Add((ramp.Mask, ramp.Amount));
            }
        }
    }

    private static int TotalMana(List<(int Mask, int Amount)> sources)
    {
        int mana = 0;
        foreach ((int Mask, int Amount) s in sources)
        {
            mana += s.Amount;
        }

        return mana;
    }

    // Fires every castable ritual in hand for THIS cast attempt: appends each fired ritual's NET produced
    // mana to availableColors. Own-cost payability is tested against a depleting COPY of the base pool
    // (snapshot taken before any burst is appended), so no ritual's output ever pays another ritual and
    // two rituals cannot reuse the same base source.
    private static void ApplyRitualBurst(
        IReadOnlyList<LibraryCard> library,
        List<int> hand,
        ReadOnlySpan<int> drawn,
        (string? Name, int Index, bool IsFinisher) target,
        int currentTurn,
        int landsInPlay,
        List<(int Mask, int Amount)> availableColors,
        GameScratch gameScratch)
    {
        List<(int Mask, int Amount)> gate = gameScratch.RitualGate;
        List<(int Mask, int Amount)> bursts = gameScratch.RitualBursts;
        gate.Clear();
        bursts.Clear();
        bool gateInitialized = false;
        int eligibleCreatures = -1;
        int remainingCreatures = 0;
        foreach (int index in hand)
        {
            LibraryCard card = library[index];
            if (card.Ritual is not OneShotMana ritual)
            {
                continue;
            }

            OneShotManaCondition condition = ritual.Condition;
            if (condition != OneShotManaCondition.None
                && (index == target.Index || (target.Index < 0 && ritual.Name == target.Name)))
            {
                continue;
            }

            if (eligibleCreatures < 0 && (condition is OneShotManaCondition.SacrificeCreature or OneShotManaCondition.CreatureCardsInGraveyard))
            {
                eligibleCreatures = CountRitualCreatures(library, drawn, currentTurn, target.Name, target.Index);
                remainingCreatures = eligibleCreatures;
            }

            int netMana = condition switch
            {
                OneShotManaCondition.None => card.ManaAmount,
                OneShotManaCondition.SacrificeCreature when remainingCreatures > 0 => card.ManaAmount,
                // The sim has no graveyard. Half the eligible draws is a conservative estimate.
                OneShotManaCondition.CreatureCardsInGraveyard => eligibleCreatures / 2 - ritual.OwnManaValue,
                OneShotManaCondition.SacrificeLands when target.IsFinisher => landsInPlay - ritual.OwnManaValue,
                _ => 0,
            };
            if (netMana <= 0)
            {
                continue;
            }

            if (!gateInitialized)
            {
                // Why: ritual costs consume a snapshot of the base pool, reused across trials.
                gate.AddRange(availableColors);
                gateInitialized = true;
            }
            if (TryConsumeOwnCost(gate, card.OneShotOwnPips ?? Array.Empty<(int, int)>(), ritual.OwnManaValue))
            {
                bursts.Add((card.ColorMask, netMana));
                if (condition == OneShotManaCondition.SacrificeCreature)
                {
                    remainingCreatures--;
                }
                else if (condition == OneShotManaCondition.SacrificeLands)
                {
                    landsInPlay = 0;
                }
            }
        }

        if (bursts.Count > 0)
        {
            availableColors.AddRange(bursts);
        }
    }

    private static int NextRitualCreatureManaValue(IReadOnlyList<LibraryCard> library, int currentTurn, int lastTurn)
    {
        int next = lastTurn;
        foreach (LibraryCard card in library)
        {
            if (card.Creature is { } creature)
            {
                int manaValue = RitualCreatureManaValue(creature);
                if (manaValue >= currentTurn)
                {
                    next = Math.Min(next, manaValue);
                }
            }
        }

        return next;
    }

    private static int RitualCreatureManaValue(SpellRequirement creature)
        => creature.PrintedManaValue ?? creature.ManaValue;

    private static int CountRitualCreatures(
        IReadOnlyList<LibraryCard> library,
        ReadOnlySpan<int> drawn,
        int currentTurn,
        string? targetName,
        int targetIndex)
    {
        int count = 0;
        foreach (int index in drawn)
        {
            SpellRequirement? creature = library[index].Creature;
            if (creature is null || RitualCreatureManaValue(creature) >= currentTurn || index == targetIndex)
            {
                continue;
            }

            // Plan and coverage targets have a known physical slot. For a per-spell target, skip one matching copy.
            if (targetIndex < 0 && creature.Name == targetName)
            {
                targetName = null;
                continue;
            }

            count++;
        }

        return count;
    }

    // Tests whether the pool can pay a ritual's own cost (colored pips + generic remainder); if so, DEPLETES
    // exactly ownManaValue units from the pool (mutating it) so a later ritual cannot reuse that capacity.
    // Payability is confirmed with the exact solver first, so a false never half-drains the pool. Depletion
    // removes a full ownManaValue units (colored pips prefer a matching source, else any source; generic
    // remainder from any source), so it never UNDER-depletes — erring only toward fewer later firings, which
    // is conservative (never an over-credit). Returns false (pool untouched) when not payable.
    private static bool TryConsumeOwnCost(
        List<(int Mask, int Amount)> pool,
        (int Bit, int Count)[] ownPips,
        int ownManaValue)
    {
        if (!ColorsCoverable(pool, ownPips, ownManaValue))
        {
            return false;
        }

        int pipTotal = 0;
        foreach ((int Bit, int Count) pip in ownPips)
        {
            for (int c = 0; c < pip.Count; c++)
            {
                RemoveOneUnit(pool, pip.Bit);
            }

            pipTotal += pip.Count;
        }

        for (int g = 0; g < Math.Max(0, ownManaValue - pipTotal); g++)
        {
            RemoveOneUnit(pool, 0);
        }

        return true;
    }

    // Removes one unit of capacity from the pool: prefers a source whose mask matches colorBit (0 = any),
    // falling back to any source with remaining capacity so a full unit is always removed when possible.
    private static void RemoveOneUnit(List<(int Mask, int Amount)> pool, int colorBit)
    {
        int fallback = -1;
        for (int s = 0; s < pool.Count; s++)
        {
            if (pool[s].Amount <= 0)
            {
                continue;
            }

            if (colorBit == 0 || (pool[s].Mask & colorBit) != 0)
            {
                pool[s] = (pool[s].Mask, pool[s].Amount - 1);
                return;
            }

            if (fallback < 0)
            {
                fallback = s;
            }
        }

        if (fallback >= 0)
        {
            pool[fallback] = (pool[fallback].Mask, pool[fallback].Amount - 1);
        }
    }

    // Capacity-aware color assignment (MQ-02): can the online sources cover every colored pip, where a
    // single source pays up to its Amount in pips but ALL of ONE chosen color (locked on first use)?
    // A multi-color source can therefore never pay two DIFFERENT colored pips.
    private static bool ColorsCoverable(List<(int Mask, int Amount)> sources, (int Bit, int Count)[] pipReq, int effectiveCost,
        HoldPaymentBudget? budget = null)
    {
        if (pipReq.Length == 0)
        {
            return TotalMana(sources) >= effectiveCost; // colorless: pure mana count
        }

        if (TotalMana(sources) < effectiveCost)
        {
            return false;
        }

        // FLAG-OFF FAST PATH: with every source worth 1 mana there is no capacity to share, so the
        // problem is the classic one-source-per-pip matching. Run the EXACT prior greedy unchanged on
        // the flat mask list (built lands-then-ramp, same order as before) so behavior is byte-identical.
        bool hasMulti = false;
        foreach ((int Mask, int Amount) s in sources)
        {
            if (s.Amount > 1)
            {
                hasMulti = true;
                break;
            }
        }

        if (!hasMulti && budget is null)
        {
            Span<int> masks = sources.Count <= 64 ? stackalloc int[sources.Count] : new int[sources.Count];
            for (int index = 0; index < sources.Count; index++)
            {
                masks[index] = sources[index].Mask;
            }

            return ColorsCoverableUnit(masks, pipReq, effectiveCost);
        }

        // MQ-02 path: at least one source makes >1 mana. The greedy above is unsound here (it can waste
        // a low-capacity source on a color a high-capacity one should cover), so solve exactly. Sizes
        // are tiny (a handful of pips, a handful of online sources), so DFS with capacity + single-color
        // lock per source is cheap and correct. Total mana >= effectiveCost is already checked, so
        // covering every colored pip guarantees the generic part too.
        int totalPips = TotalPips(pipReq);

        // Why: this runs on each castability check, so keep ordinary pip sets off the heap.
        Span<int> demands = totalPips <= StackPipLimit ? stackalloc int[totalPips] : new int[totalPips];
        ExpandPipDemands(pipReq, demands);

        // Group identical colors together so the DFS tries lock-reuse before consuming a fresh source.
        demands.Sort();

        Span<int> remaining = sources.Count <= 64 ? stackalloc int[sources.Count] : new int[sources.Count];
        Span<int> locked = sources.Count <= 64 ? stackalloc int[sources.Count] : new int[sources.Count];
        locked.Clear();
        for (int s = 0; s < sources.Count; s++)
        {
            remaining[s] = sources[s].Amount;
        }

        return CoverPips(sources, demands, 0, remaining, locked, budget);
    }

    // Exact backtracking: assign demand[d..] to sources, each source paying up to its remaining capacity
    // in pips of ONE locked color. Returns true iff every demand can be covered simultaneously.
    private static bool CoverPips(List<(int Mask, int Amount)> sources, ReadOnlySpan<int> demands, int d, Span<int> remaining, Span<int> locked,
        HoldPaymentBudget? budget)
    {
        if (budget is not null && !budget.TryVisit())
        {
            return false;
        }

        if (d >= demands.Length)
        {
            return true;
        }

        int color = demands[d];
        for (int s = 0; s < sources.Count && budget?.Exhausted != true; s++)
        {
            if (remaining[s] <= 0 || (sources[s].Mask & color) == 0 || (locked[s] != 0 && locked[s] != color))
            {
                continue;
            }

            int prevLocked = locked[s];
            locked[s] = color;
            remaining[s]--;

            if (CoverPips(sources, demands, d + 1, remaining, locked, budget))
            {
                return true;
            }

            remaining[s]++;
            locked[s] = prevLocked;
        }

        return false;
    }

    // The original (pre-MQ-02) greedy matching, operating on a flat mask list with each source used at
    // most once. Preserved verbatim so the flag-off path stays byte-identical to historic behavior.
    private static bool ColorsCoverableUnit(ReadOnlySpan<int> sources, (int Bit, int Count)[] pipReq, int effectiveCost)
    {
        // Expand the pip requirement into a flat list of single-color demands, hardest-constrained
        // first (rarest color among the sources). Then greedily assign the most-restrictive source.
        int totalPips = TotalPips(pipReq);

        if (sources.Length < effectiveCost)
        {
            return false;
        }

        Span<int> demands = totalPips <= StackPipLimit ? stackalloc int[totalPips] : new int[totalPips];
        ExpandPipDemands(pipReq, demands);

        Span<bool> used = sources.Length <= 64 ? stackalloc bool[sources.Length] : new bool[sources.Length];
        used.Clear();

        for (int d = 0; d < totalPips; d++)
        {
            int rarest = -1;
            int rarestCount = int.MaxValue;
            for (int j = d; j < totalPips; j++)
            {
                int count = 0;
                for (int s = 0; s < sources.Length; s++)
                {
                    if (!used[s] && (sources[s] & demands[j]) != 0)
                    {
                        count++;
                    }
                }

                if (count < rarestCount)
                {
                    rarestCount = count;
                    rarest = j;
                }
            }

            if (rarest < 0 || rarestCount == 0)
            {
                return false; // a pip cannot be covered
            }

            (demands[d], demands[rarest]) = (demands[rarest], demands[d]);

            int pick = -1;
            int pickColors = int.MaxValue;
            for (int s = 0; s < sources.Length; s++)
            {
                if (used[s] || (sources[s] & demands[d]) == 0)
                {
                    continue;
                }

                int colorCount = PopCount(sources[s]);
                if (colorCount < pickColors)
                {
                    pickColors = colorCount;
                    pick = s;
                }
            }

            if (pick < 0)
            {
                return false;
            }

            used[pick] = true;
        }

        // All pips covered; we already checked total mana >= effectiveCost, so the generic part is
        // satisfied by the remaining sources (generic accepts any source).
        return true;
    }

    private static int PopCount(int mask) => System.Numerics.BitOperations.PopCount((uint)mask);

    /// <summary>
    /// MQ-02 test seam: drive the capacity-aware color assignment directly with domain types, so the
    /// single-color-lock payment rule can be unit-tested deterministically (no Monte-Carlo). Each
    /// source is (its colors, mana amount); a source pays up to its amount in pips of ONE chosen color.
    /// </summary>
    internal static bool ColorsCoverableForTest(
        IReadOnlyList<(IReadOnlyList<ManaColor> Colors, int Amount)> sources,
        IReadOnlyList<(ManaColor Color, int Count)> pips,
        int effectiveCost)
    {
        var src = sources.Select(s => (ColorsToMask(s.Colors), s.Amount)).ToList();
        (int Bit, int Count)[] pipReq = pips.Select(p => (ColorBit(p.Color), p.Count)).ToArray();
        return ColorsCoverable(src, pipReq, effectiveCost);
    }

    /// <summary>
    /// Plays one land using already-online board sources and the supplied hand order.
    /// Returns the chosen land's name, or null if no land was played.
    /// </summary>
    internal static string? PlayOneLandChoiceForTest(
        IReadOnlyList<IReadOnlyList<ManaColor>> boardLands,
        IReadOnlyList<(string Name, IReadOnlyList<ManaColor> Colors, bool EntersTapped)> handLands,
        IReadOnlyList<(ManaColor Color, int Count)> pips,
        int currentTurn,
        int turn)
    {
        var landsOnBoard = boardLands
            .Select(colors => new PlayedLand(ColorsToMask(colors), currentTurn, 1, 0))
            .ToList();
        var library = handLands.Select(land => new LibraryCard(
            land.EntersTapped ? CardKind.TappedLand : CardKind.UntappedLand,
            ColorsToMask(land.Colors), deployCost: 0, isLand: true)).ToArray();
        int[] handIndices = Enumerable.Range(0, library.Length).ToArray();
        var hand = handIndices.ToList();
        bool[] active = Enumerable.Repeat(true, library.Length).ToArray();
        (int Bit, int Count)[] pipReq = pips.Select(pip => (ColorBit(pip.Color), pip.Count)).ToArray();

        PlayOneLand(library, active, hand, landsOnBoard, new List<int>(), currentTurn, turn, pipReq);

        return handIndices.Except(hand).Select(index => handLands[index].Name).SingleOrDefault();
    }

    /// <summary>
    /// Plan-02 test seam: resolve a conditional-count land's tapped-vs-untapped state against an
    /// explicit per-trial history of already-played land basic types.
    /// </summary>
    internal static bool ConditionalCountLandEntersUntappedForTest(
        CountConditionKind countCondition,
        int countThreshold,
        IReadOnlyList<string> countTypeFilter,
        IReadOnlyList<IReadOnlyList<string>> previouslyPlayedLandTypes)
    {
        int countTypeMask = BasicTypeMask(countTypeFilter);
        var history = previouslyPlayedLandTypes
            .Select(types => new PlayedLand(0, 0, 1, BasicTypeMask(types)))
            .ToList();

        var played = new LibraryCard(
            CardKind.ConditionalCountLand,
            colorMask: 0,
            deployCost: 0,
            isLand: true,
            countCondition: countCondition,
            countThreshold: countThreshold,
            countTypeMask: countTypeMask,
            basicTypeMask: countTypeMask);

        return ConditionalCountLandEntersUntapped(played, history);
    }

    // Deals one trial's opening hand: re-roll each partial source's Bernoulli (full sources stay active —
    // callers set active=true once before the trial loop and nothing flips a full slot), reshuffle the
    // prefix, then run the London mulligan. Returns the kept size (7/6/5). Shared by the per-spell and
    // plan-presence passes so the deal — and, critically, its RNG draw order (partials, shuffle,
    // mulligan) — is identical across both reads.
    private static int DealHand(
        IReadOnlyList<LibraryCard> library, int[] shuffled, int[] deck0, bool[] active, int[] partialIndices,
        Random rng, double avgMv, int prefix, bool isSingleton, bool colorAware, int deckColorCount)
    {
        foreach (int pi in partialIndices)
        {
            active[pi] = rng.NextDouble() < library[pi].ActivationWeight;
        }

        Array.Copy(deck0, shuffled, library.Count);
        ShufflePrefix(shuffled, prefix, rng);
        return LondonMulligan(library, shuffled, active, rng, avgMv, prefix, isSingleton, colorAware, deckColorCount, out _);
    }

    // ---- London mulligan ------------------------------------------------------------------

    // Draws 7, keeps on a land-count band; otherwise mulligans to 6 then 5, bottoming highest-cost
    // non-lands first (London: see all 7, choose what to bottom). Returns the kept hand size, with
    // the kept cards moved to the front of `shuffled`. Bands widen with average mana value so a
    // higher curve tolerates more lands.
    private static int LondonMulligan(IReadOnlyList<LibraryCard> library, int[] shuffled, bool[] active, Random? rng,
        double avgMv, int prefix, bool isSingleton, bool colorAware, int deckColorCount, out int keepAttempt,
        ManabaseGoalTrialSchedule? schedule = null)
    {
        double highCurveKeepProbability = LondonMulliganKeepRule.HighCurveKeepProbability(avgMv);
        int last = LondonMulliganKeepRule.LastDepth(isSingleton);
        for (int depth = 0; depth <= last; depth++)
        {
            // Depth 0's prefix is already shuffled by the caller; each later depth reshuffles to draw
            // a genuinely fresh 7.
            if (schedule is not null)
            {
                schedule.OrderAt(depth).CopyTo(shuffled);
            }
            else if (depth > 0)
            {
                ShufflePrefix(shuffled, prefix, rng!);
            }

            int lands = CountLands(library, active, shuffled, 7);
            LondonMulliganKeepRule rule = LondonMulliganKeepRule.AtDepth(depth, isSingleton);
            bool forced = depth == last;
            bool hasRamp = rule.RampGate && lands == rule.LowLands
                && CountRamp(library, active, shuffled, 7) >= 1;
            bool landsOk = schedule is null
                ? rule.Accepts(lands, hasRamp, highCurveKeepProbability, rng!)
                : rule.Accepts(lands, hasRamp, highCurveKeepProbability, schedule.KeepRollAt(depth));

            // MQ-05: a non-forced keep also needs the opening lands to show enough distinct colors.
            // Gate is a no-op when the flag is off or this is the forced final keep — in those cases the
            // land-count band alone decides, byte-identical to pre-MQ-05. (ColorKeepSatisfied also
            // no-ops mono decks internally.)
            bool colorOk = !colorAware || forced
                || ColorKeepSatisfied(OpeningLandColorMask(library, active, shuffled, 7), lands, deckColorCount);

            if ((landsOk && colorOk) || forced)
            {
                // Bottom `bottom` cards: non-lands first, highest deploy/mana cost first, so we keep
                // our lands and cheapest spells (London choose-and-bottom). Free-mull depths bottom 0.
                if (rule.Bottom > 0)
                {
                    BottomCards(library, shuffled, toBottom: rule.Bottom, prefix: prefix);
                }

                keepAttempt = depth;
                return rule.Keep;
            }
        }

        keepAttempt = last;
        return 5;
    }

    // Fisher-Yates over the first `count` slots. Enough because we only inspect the opening 7 plus
    // one draw per simulated turn; shuffling the whole ~99-card library every trial is wasteful.
    private static void ShufflePrefix(int[] shuffled, int count, Random rng)
    {
        int n = shuffled.Length;
        int limit = Math.Min(count, n);
        for (int i = 0; i < limit; i++)
        {
            int j = i + rng.Next(n - i);
            (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
        }
    }

    private static int CountLands(IReadOnlyList<LibraryCard> library, bool[] active, int[] shuffled, int top)
    {
        int n = Math.Min(top, shuffled.Length);
        int lands = 0;
        for (int i = 0; i < n; i++)
        {
            // An inactive partial land is dead this game — don't count it toward the keep band.
            if (active[shuffled[i]] && library[shuffled[i]].IsLand)
            {
                lands++;
            }
        }

        return lands;
    }

    // Ramp pieces among the top `top` cards, used to gate a 2-land keep (a thin hand is keepable only
    // with acceleration). Mirrors CountLands' inactive-partial guard.
    private static int CountRamp(IReadOnlyList<LibraryCard> library, bool[] active, int[] shuffled, int top)
    {
        int n = Math.Min(top, shuffled.Length);
        int ramp = 0;
        for (int i = 0; i < n; i++)
        {
            if (active[shuffled[i]] && library[shuffled[i]].Kind == CardKind.Ramp)
            {
                ramp++;
            }
        }

        return ramp;
    }

    // MQ-05: distinct colors the deck demands across all spell pips (low 5 bits), capped at 5.
    private static int DeckColorCount(ManabaseDeck deck)
    {
        int mask = 0;
        foreach (SpellRequirement spell in deck.Spells)
        {
            foreach (KeyValuePair<ManaColor, int> pip in spell.Pips)
            {
                if (pip.Key != ManaColor.Colorless && pip.Value > 0)
                {
                    mask |= ColorBit(pip.Key);
                }
            }
        }

        return CountColors(mask);
    }

    // MQ-05: union of the color masks of the active LANDS in the opening `top` cards. Ramp is excluded
    // (it must be cast before it makes color) — mirrors the land-only basis of the count band.
    private static int OpeningLandColorMask(IReadOnlyList<LibraryCard> library, bool[] active, int[] shuffled, int top)
    {
        int n = Math.Min(top, shuffled.Length);
        int mask = 0;
        for (int i = 0; i < n; i++)
        {
            if (active[shuffled[i]] && library[shuffled[i]].IsLand)
            {
                mask |= library[shuffled[i]].ColorMask;
            }
        }

        return mask;
    }

    // Popcount over the five color bits.
    private static int CountColors(int mask) => BitOperations.PopCount((uint)(mask & 0b11111));

    // MQ-05 color gate (flag-on, non-forced case only). True ⇒ this opener's lands show enough distinct
    // colors to keep. Mono decks (deckColorCount <= 1) always pass — the gate is a no-op for them.
    // Threshold = min(deckColorCount, lands, ColorKeepCap): never demand more colors than the deck
    // plays, than the hand could physically show, or than the cap (2).
    private static bool ColorKeepSatisfied(int openingLandColorMask, int lands, int deckColorCount)
        => deckColorCount <= 1
            || CountColors(openingLandColorMask) >= Math.Min(Math.Min(deckColorCount, lands), ColorKeepCap);

    /// <summary>
    /// Test seam for the MQ-05 color-keep gate: exposes <c>ColorKeepSatisfied</c> over the colors the
    /// opening lands can tap, so the threshold logic is unit-testable without driving the Monte-Carlo
    /// loop. <paramref name="openingLandColors"/> is the UNION of colors across the kept lands.
    /// </summary>
    internal static bool ColorKeepSatisfiedForTest(IReadOnlyList<ManaColor> openingLandColors, int lands, int deckColorCount)
        => ColorKeepSatisfied(ColorsToMask(openingLandColors), lands, deckColorCount);

    // Move `toBottom` cards from the 7-card look to the bottom: non-lands first, highest cost first.
    // After this, the first (7 - toBottom) slots are the kept hand. `prefix` is the caller's shuffled
    // window (7 + turn + grace + 2, clamped to the library) — only these slots hold a genuine random
    // sample, so a bottomed card is parked at the FAR end of it, not in the unshuffled physical tail.
    private static void BottomCards(IReadOnlyList<LibraryCard> library, int[] shuffled, int toBottom, int prefix)
    {
        // Sort indices [0,7) so the BOTTOMED ones (worst keeps) sort to the end: lands are best keeps,
        // then cheap non-lands; bottom the most expensive non-lands. Stable enough for our purpose.
        int top = Math.Min(7, shuffled.Length);

        // London bottoming is only well-defined against a full 7-card look: every bottoming depth in
        // the schedule keeps `keep` and bottoms `toBottom` with keep + toBottom == 7. With a library
        // smaller than 7 (degenerate unit fixtures only — real 60/99-card decks always have ≥ 7 in the
        // library) keep + toBottom would exceed the deck, so a "bottomed" card could land back inside
        // the kept hand [0, keep). Skip bottoming entirely in that case: keep the opener as dealt.
        if (top < 7)
        {
            return;
        }

        // Never bottom more cards than the opening window holds — a tiny/empty library (e.g. a deck
        // that is only commanders, librarySize == 0) would otherwise drive keptBoundary negative and
        // index shuffled[-1]. Clamp so the loop is a no-op when there's nothing to bottom.
        toBottom = Math.Min(toBottom, top);

        // Simple selection: repeatedly find the "worst to keep" card in [0, kept+...) and swap it out
        // to the tail of the 7-window, then drop it past the kept boundary.
        int keptBoundary = top; // shrinks as we bottom cards toward the tail
        for (int b = 0; b < toBottom; b++)
        {
            int worst = 0;
            for (int i = 1; i < keptBoundary; i++)
            {
                if (WorseKeep(library[shuffled[i]], library[shuffled[worst]]))
                {
                    worst = i;
                }
            }

            keptBoundary--;
            (shuffled[worst], shuffled[keptBoundary]) = (shuffled[keptBoundary], shuffled[worst]);

            // M1: the bottomed card now sits at slot `keptBoundary`, which is exactly where the turn
            // loop's draw pointer starts (drawPtr == kept size). Left here, a mulligan would
            // deterministically redraw the very card it just bottomed on turn 1. Relocate it to the FAR
            // END of the shuffled prefix (prefix carries a +2 slot margin past the deepest draw any
            // game length reaches, so [prefix-toBottom, prefix) is never drawn) and pull the uniform-
            // random card sitting there UP into the draw zone. Parking in the shuffled prefix — not the
            // unshuffled physical tail — is what makes the replacement a real random draw instead of the
            // deterministic filler that pads the library's end. Guarded so a degenerate tiny fixture
            // (prefix == library and no never-drawn margin) falls back to in-window placement rather
            // than corrupting the kept prefix.
            int bottomSlot = prefix - 1 - b;
            if (bottomSlot > keptBoundary)
            {
                (shuffled[keptBoundary], shuffled[bottomSlot]) = (shuffled[bottomSlot], shuffled[keptBoundary]);
            }
        }
    }

    // True if `a` is a worse card to keep than `b`: prefer keeping lands; among non-lands prefer
    // cheaper (lower deploy/mana cost) ones, so the most expensive non-land is the first to bottom.
    private static bool WorseKeep(LibraryCard a, LibraryCard b)
    {
        if (a.IsLand != b.IsLand)
        {
            return !a.IsLand; // a non-land is worse to keep than a land
        }

        if (a.IsLand)
        {
            return false; // two lands: equally good to keep
        }

        // Two non-lands: the higher-cost one is worse to keep. Ramp uses DeployCost; filler is 0,
        // so filler is kept over expensive ramp (it's cheaper to "spend" later). Treat filler cost
        // as a small constant so a 0-cost rock isn't preferred-bottomed over filler.
        int costA = a.Kind == CardKind.Filler ? 3 : a.DeployCost;
        int costB = b.Kind == CardKind.Filler ? 3 : b.DeployCost;
        return costA > costB;
    }

    // ---- helpers --------------------------------------------------------------------------

    private static string DeriveLimitingFactor(bool colorless, int manaShort, int colorShort, SpellRequirement spell)
    {
        if (colorless)
        {
            return "mana";
        }

        if (manaShort == 0 && colorShort == 0)
        {
            return "mana"; // (near-)always castable; nominal
        }

        if (manaShort > colorShort * 2)
        {
            return "mana";
        }

        if (colorShort > manaShort * 2)
        {
            return "color:" + MostMissingColor(spell);
        }

        return "both";
    }

    private static string MostMissingColor(SpellRequirement spell)
    {
        // The color with the most pips is the likeliest culprit when colors are the bottleneck.
        ManaColor worst = ManaColor.Colorless;
        int max = 0;
        foreach (KeyValuePair<ManaColor, int> pip in spell.Pips)
        {
            if (pip.Key != ManaColor.Colorless && pip.Value > max)
            {
                max = pip.Value;
                worst = pip.Key;
            }
        }

        if (max == 0)
        {
            if (spell.SnowPips > spell.TrueColorlessPips)
            {
                return SourceRequirementCategory.Snow.DisplayLabel();
            }

            if (spell.TrueColorlessPips > 0)
            {
                return SourceRequirementCategory.Colorless.DisplayLabel();
            }
        }

        return worst.ToString();
    }

    // Deterministic, stable across runs and platforms (NOT string.GetHashCode, which is randomized
    // per-process). FNV-1a over the UTF-16 code units.
    private static int StableSeed(string name)
    {
        unchecked
        {
            const uint offset = 2166136261;
            const uint prime = 16777619;
            uint hash = offset;
            foreach (char c in name)
            {
                hash ^= c;
                hash *= prime;
            }

            return (int)hash;
        }
    }
}
