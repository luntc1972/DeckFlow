namespace DeckFlow.Core.Manabase;

public static partial class CastabilitySimulator
{
    private enum GoalTrialOutcome
    {
        Failed,
        Succeeded,
        Unscored,
    }

    private readonly record struct GoalTrial(GoalTrialOutcome CommanderCast, GoalTrialOutcome AnswerHold);

    /// <summary>
    /// Compares the supplied physical slot with one inert nonland and the proposal using shared
    /// per-trial, per-attempt physical permutations. Each variant makes its own London keep decision.
    /// </summary>
    /// <param name="request">Explicit ordered physical slots and a proposal carrying the replaced slot's ID.</param>
    /// <returns>Variant results and all three contrasts, with unscored answer outcomes retained.</returns>
    public static CommanderGoalComparisonResult CompareCommanderGoal(CommanderGoalComparisonRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.BaselineSlots);
        ArgumentNullException.ThrowIfNull(request.Proposal);
        ArgumentNullException.ThrowIfNull(request.Commander);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.DeadlineTurn);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.Trials);
        if (!request.Commander.IsCommander || request.Commander.HasUnscoredBoardScaledCost || request.Commander.Quantity != 1)
        {
            throw new ArgumentException("Supply one commander with a modeled fixed cost.", nameof(request));
        }

        if (request.Answer is { } answer && !IsSupportedGoalAnswer(answer))
        {
            throw new ArgumentException("Supply a noncommander instant with a modeled fixed cost.", nameof(request));
        }

        CommanderGoalLibrarySlot[] slots = request.BaselineSlots.ToArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (CommanderGoalLibrarySlot slot in slots)
        {
            ArgumentNullException.ThrowIfNull(slot);
            if (string.IsNullOrWhiteSpace(slot.SlotId) || !seen.Add(slot.SlotId))
            {
                throw new ArgumentException("Each physical slot requires a unique nonempty ID.", nameof(request));
            }
        }

        int cut = Array.FindIndex(slots, slot => slot.SlotId == request.Proposal.SlotId);
        if (cut < 0)
        {
            throw new ArgumentException("The proposal must identify exactly one existing physical slot.", nameof(request));
        }

        LibraryCard[] baselineCards = slots.Select(slot => BuildComparisonSlot(slot, request)).ToArray();
        LibraryCard[] neutralCards = (LibraryCard[])baselineCards.Clone();
        LibraryCard[] proposalCards = (LibraryCard[])baselineCards.Clone();
        neutralCards[cut] = new LibraryCard(CardKind.Filler, 0, 0, false);
        proposalCards[cut] = BuildComparisonSlot(request.Proposal, request);

        CommanderGoalLibrarySlot[] neutralSlots = (CommanderGoalLibrarySlot[])slots.Clone();
        CommanderGoalLibrarySlot[] proposalSlots = (CommanderGoalLibrarySlot[])slots.Clone();
        neutralSlots[cut] = new CommanderGoalLibrarySlot(slots[cut].SlotId, "(inert nonland)");
        proposalSlots[cut] = request.Proposal;

        (int Bit, int Count)[] pips = PipArray(request.Commander, request.ColorlessSnow);
        int cost = Math.Max(request.Commander.ManaValue, TotalPips(pips));
        var baseline = new ComparisonVariant(slots, baselineCards, request, pips, cost);
        var neutral = new ComparisonVariant(neutralSlots, neutralCards, request, pips, cost);
        var proposal = new ComparisonVariant(proposalSlots, proposalCards, request, pips, cost);
        var schedule = new ManabaseGoalTrialSchedule(slots.Length, LondonMulliganKeepRule.LastDepth(isSingleton: true) + 1, request.Seed);
        var neutralVsBaseline = new ComparisonContrast(request.Answer is not null);
        var proposalVsBaseline = new ComparisonContrast(request.Answer is not null);
        var proposalVsNeutral = new ComparisonContrast(request.Answer is not null);
        for (int trial = 0; trial < request.Trials; trial++)
        {
            schedule.PrepareTrial(trial);
            GoalTrial baselineTrial = baseline.RunTrial(schedule);
            GoalTrial neutralTrial = neutral.RunTrial(schedule);
            GoalTrial proposalTrial = proposal.RunTrial(schedule);
            neutralVsBaseline.Observe(baselineTrial, neutralTrial);
            proposalVsBaseline.Observe(baselineTrial, proposalTrial);
            proposalVsNeutral.Observe(neutralTrial, proposalTrial);
        }

        return new CommanderGoalComparisonResult(slots[cut].SlotId, slots[cut].CardName, request.Proposal.CardName,
            Array.AsReadOnly(slots.Select(slot => slot.SlotId).ToArray()), request.Seed, request.Trials,
            baseline.BuildResult(), neutral.BuildResult(), proposal.BuildResult(),
            neutralVsBaseline.BuildResult(), proposalVsBaseline.BuildResult(), proposalVsNeutral.BuildResult());
    }

    private static LibraryCard BuildComparisonSlot(CommanderGoalLibrarySlot slot, CommanderGoalComparisonRequest request)
    {
        if (string.IsNullOrWhiteSpace(slot.CardName) || slot.CardName.Equals(request.Commander.Name, StringComparison.OrdinalIgnoreCase)
            || !double.IsFinite(slot.ActivationProbability) || slot.ActivationProbability is < 0 or > 1)
        {
            throw new ArgumentException("A physical library card requires a name and a valid activation probability.", nameof(request));
        }

        if (slot.Spell is { } spell && (spell.IsCommander || spell.Quantity != 1 || spell.Name != slot.CardName))
        {
            throw new ArgumentException("A physical spell must represent one matching noncommander card.", nameof(request));
        }

        if (slot.Source is { } source && (source.IsConditional || source.IsCommander || source.Name != slot.CardName
            || (!source.IsLand && source.DeployCost is null && slot.Spell?.IsManaSource != true)))
        {
            throw new ArgumentException("A source must represent one physical card with a modeled deploy cost.", nameof(request));
        }

        if (slot.Ritual is { } ritual && (slot.Source is not null || ritual.Condition != OneShotManaCondition.None
            || ritual.Name != slot.CardName || ritual.OwnManaValue < 0 || ritual.ProducedAmount <= ritual.OwnManaValue))
        {
            throw new ArgumentException("A ritual must specify fixed net-positive mana on its physical card.", nameof(request));
        }

        if (slot.Source is null && (slot.ActivationProbability != 1 || slot.UnsupportedHoldActivation))
        {
            throw new ArgumentException("Activation traits apply only to a recurring source.", nameof(request));
        }

        bool isAnswer = request.Answer is { } declared && slot.CardName.Equals(declared.Name, StringComparison.OrdinalIgnoreCase);
        if (isAnswer && (slot.Source is not null || slot.Ritual is not null || slot.Spell is not { } actual
            || !IsSupportedGoalAnswer(actual) || !SameGoalCost(actual, request.Answer!)))
        {
            throw new ArgumentException("An answer slot must specify the matching physical instant cost.", nameof(request));
        }

        var cardDeck = new ManabaseDeck
        {
            TotalCards = 1,
            AverageManaValue = 0,
            Sources = slot.Source is { } physicalSource ? [physicalSource] : [],
            Spells = slot.Ritual is null && slot.Spell is { } physicalSpell ? [physicalSpell] : [],
            OneShots = slot.Ritual is { } physicalRitual ? [physicalRitual] : [],
        };
        // Materialize a single described card through the existing mana classifier. Slot order
        // comes exclusively from the explicit physical library, never from a bucketed full deck.
        LibraryCard card = BuildLibrary(cardDeck, 1, request.UseManaQuantity, request.GateRampOnCastable, request.RitualBurst,
            request.ColorlessSnow, excludeSourceName: null)[0];
        if ((slot.Source is not null && !card.IsLand && card.Kind != CardKind.Ramp)
            || (slot.Ritual is not null && request.RitualBurst && card.Kind != CardKind.OneShotMana))
        {
            throw new ArgumentException("The supplied traits do not materialize as one modeled physical card.", nameof(request));
        }

        return card with
        {
            ActivationWeight = slot.ActivationProbability,
            IsHeldAnswer = isAnswer,
            IsUnsupportedForAnswerHold = card.IsUnsupportedForAnswerHold || slot.UnsupportedHoldActivation || slot.ActivationProbability < 1,
        };
    }

    private static bool IsSupportedGoalAnswer(SpellRequirement spell)
        => !spell.IsCommander && !spell.IsManaSource && spell.Kinds == SpellKinds.Instant && !spell.HasUnscoredBoardScaledCost;

    private static bool SameGoalCost(SpellRequirement left, SpellRequirement right)
        => left.ManaValue == right.ManaValue && left.TrueColorlessPips == right.TrueColorlessPips && left.SnowPips == right.SnowPips
            && left.Pips.Count == right.Pips.Count && left.Pips.All(pip => right.Pips.TryGetValue(pip.Key, out int count) && count == pip.Value);

    private sealed class ComparisonVariant
    {
        private readonly LibraryCard[] _library;
        private readonly CommanderGoalComparisonRequest _request;
        private readonly (int Bit, int Count)[] _pips;
        private readonly int _cost;
        private readonly int _colorCount;
        private readonly double _average;
        private readonly AnswerHoldGoal? _holdGoal;
        private readonly GameScratch _scratch = new();
        private readonly List<(int Mask, int Amount)> _available = new(20);
        private readonly List<int> _onlineLandMasks = new(20);
        private readonly int[] _shuffled;
        private readonly bool[] _active;
        private readonly int[] _keepsByAttempt = new int[LondonMulliganKeepRule.LastDepth(isSingleton: true) + 1];
        private int _castTrials;

        public ComparisonVariant(
            CommanderGoalLibrarySlot[] slots,
            LibraryCard[] library,
            CommanderGoalComparisonRequest request,
            (int Bit, int Count)[] pips,
            int cost)
        {
            _library = library;
            _request = request;
            _pips = pips;
            _cost = cost;
            _shuffled = new int[library.Length];
            _active = new bool[library.Length];
            _holdGoal = request.Answer is { } answer ? new AnswerHoldGoal(answer, pips, cost, request.ColorlessSnow) : null;
            _average = Math.Round(slots.Where(slot => slot.Source?.IsLand != true)
                .Select(slot => LondonMulliganKeepRule.CapCurveManaValue(
                    slot.Spell?.PrintedManaValue ?? slot.Spell?.ManaValue ?? slot.Ritual?.OwnManaValue ?? slot.Source?.DeployCost ?? 0))
                .DefaultIfEmpty().Average(), 2);
            if (request.ColorAwareMulligan)
            {
                _colorCount = DeckColorCount(new ManabaseDeck
                {
                    TotalCards = slots.Length + 1,
                    AverageManaValue = _average,
                    Sources = [],
                    Spells = [request.Commander, .. slots.Where(slot => slot.Spell is not null).Select(slot => slot.Spell!)],
                });
            }
        }

        public GoalTrial RunTrial(ManabaseGoalTrialSchedule schedule)
        {
            for (int slot = 0; slot < _active.Length; slot++)
            {
                _active[slot] = schedule.ActivationRollAt(slot) < _library[slot].ActivationWeight;
            }

            int keep = LondonMulligan(_library, _shuffled, _active, rng: null, _average, _library.Length,
                isSingleton: true, _request.ColorAwareMulligan, _colorCount, out int attempt, schedule);
            _keepsByAttempt[attempt]++;
            bool cast = SimulateGame(_library, _shuffled, _active, Math.Min(keep, _library.Length),
                Math.Max(1, _request.Commander.ManaValue), _cost, _pips, _available, byTurn3Colors: null, _onlineLandMasks,
                _scratch, _request.GateRampOnCastable, _request.RitualBurst,
                (_request.Commander.Name, -1, _request.Commander.IsFinisher), trackEarlyCast: false,
                out _, out _, out _, out _, out _, out _, _request.DeadlineTurn, _holdGoal);
            if (cast)
            {
                _castTrials++;
            }

            return new GoalTrial(cast ? GoalTrialOutcome.Succeeded : GoalTrialOutcome.Failed,
                cast && _holdGoal is not null ? _holdGoal.LastOutcome : GoalTrialOutcome.Failed);
        }

        public CommanderGoalVariantResult BuildResult()
        {
            CommanderAnswerHoldResult? held = _holdGoal?.BuildResult(_request.Trials, _castTrials);
            return new CommanderGoalVariantResult(_castTrials, held?.HeldTrials, held?.UnscoredTrials,
                Array.AsReadOnly(_keepsByAttempt));
        }
    }

    private sealed class ComparisonContrast(bool hasAnswer)
    {
        private readonly int[,] _cast = new int[3, 3];
        private readonly int[,]? _hold = hasAnswer ? new int[3, 3] : null;

        public void Observe(GoalTrial left, GoalTrial right)
        {
            _cast[(int)left.CommanderCast, (int)right.CommanderCast]++;
            if (_hold is not null)
            {
                _hold[(int)left.AnswerHold, (int)right.AnswerHold]++;
            }
        }

        public CommanderGoalContrast BuildResult()
            => new(BuildCounts(_cast), _hold is null ? null : BuildCounts(_hold));

        private static CommanderGoalPairedCounts BuildCounts(int[,] counts)
        {
            const GoalTrialOutcome failed = GoalTrialOutcome.Failed;
            const GoalTrialOutcome succeeded = GoalTrialOutcome.Succeeded;
            const GoalTrialOutcome unscored = GoalTrialOutcome.Unscored;
            int Count(GoalTrialOutcome left, GoalTrialOutcome right) => counts[(int)left, (int)right];

            return new CommanderGoalPairedCounts(Count(succeeded, succeeded), Count(succeeded, failed),
                Count(failed, succeeded), Count(failed, failed), Count(succeeded, unscored), Count(failed, unscored),
                Count(unscored, succeeded), Count(unscored, failed), Count(unscored, unscored));
        }
    }
}
