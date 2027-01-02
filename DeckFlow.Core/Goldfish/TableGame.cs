using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Owns the seats, turn order, shared triggers, and outcome of one simulated table game.</summary>
internal sealed partial class TableGame
{
    /// <summary>Describes a life change and the seat and effect responsible for it.</summary>
    internal readonly record struct LifeChange(int Seat, double Amount, int? Source, TableLossCause Cause, bool ByCombo = false);

    /// <summary>Holds one player's table state and forwards the player driver's game actions.</summary>
    internal sealed class Seat : IGoldfishDriver
    {
        private readonly TableGame _game;

        /// <summary>Creates the state for a deck's assigned seat.</summary>
        internal Seat(TableGame game, GoldfishDeck deck, int position, int seed, int index, GoldfishScript? script)
        {
            _game = game;
            Position = position;
            int stream = PodRules.FirstTableDeckStream + position * 2;
            Player = new GoldfishPlayer(this, deck, PodRules.Stream(seed, index, stream), PodRules.Stream(seed, index, stream + 1),
                PodRules.StreamSeed(seed, index, PodRules.FirstTableApproximationStream + position), script, game._queue);
        }

        internal bool ProtectedUntilUntap { get; set; }
        internal TableGame Game => _game;
        internal int Position { get; }
        internal GoldfishPlayer Player { get; }
        internal double Life { get; set; } = PodRules.StartingLife;
        internal int Poison { get; set; }
        internal int? LethalPoisonSource { get; set; }
        internal TableLoss? Loss { get; set; }
        internal bool MainPhase { get; set; }
        internal int SweepersCast { get; set; }
        internal int SweepersSuffered { get; set; }
        internal int CommanderRemovals { get; private set; }
        internal int PrecombatCommanderRemovalAttempts { get; set; }
        internal int CoreRemovalCounterspellsUsed { get; set; }
        internal int CoreRemovalHeroicInterventionsUsed { get; set; }
        /// <summary>Checks whether a supported sweeper is worth using against the current table.</summary>
        internal bool CanSweepWith(TableRemoval.Interaction removal) => CanCastInteraction && _game.IsSweepWorthwhile(this, removal);
        /// <summary>Applies the selected sweeper to the relevant table permanents.</summary>
        internal void Sweep(TableRemoval.Interaction removal) => _game.Sweep(this, removal);
        /// <summary>Returns the living opponents' eligible nonland permanents to hand.</summary>
        internal void ReturnOpposingNonlands() => _game.ReturnOpposingNonlands(this);
        internal bool CanCastInteraction => MainPhase && !_game._queue.IsResolving && Loss is null && !_game.Finished;
        /// <summary>Finds a legal target for the removal spell on this seat's current turn window.</summary>
        internal TableRemoval.Target FindRemoval(GoldfishCard card) => CanCastInteraction ? TableRemoval.Find(_game, this, card) : default;
        internal Dictionary<(int Seat, int Commander), int>? CommanderDamage { get; set; }

        /// <summary>Creates a scope for shared reactions that must wait until the cast action settles.</summary>
        GoldfishTriggerQueue.CastScope IGoldfishDriver.DeferCastTriggers() =>
            _game._hasOpponentCastEvents || _game._hasOpponentDrawEvents ? _game._queue.DeferCastTriggers() : default;

        /// <summary>Indicates whether this game needs to check continuous casting restrictions.</summary>
        bool IGoldfishDriver.ChecksCastingRestrictions => _game._hasCastingRestrictions;

        /// <summary>Checks whether the seat may cast this spell from the indicated zone.</summary>
        bool IGoldfishDriver.MayCastSpell(GoldfishCard spell, bool fromHand,
            GoldfishCastingRestrictions.Projection earlier, ReadOnlySpan<int> resolved) =>
            _game.MayCastUnderTableRules(this, spell, fromHand, earlier, resolved);

        /// <summary>Queues opposing reactions to this seat casting a spell.</summary>
        void IGoldfishDriver.SpellCast()
        {
            _game.SpellsCastThisTurn++;
            if (!_game._hasOpponentCastEvents)
            {
                return;
            }

            foreach (Seat seat in _game.Seats)
            {
                if (seat != this && seat.Player.HasOpponentCastEvents)
                {
                    seat.Player.QueueTrigger(Trigger.OpponentCastsSpell, casterPosition: Position);
                }
            }
        }

        /// <summary>Queues relevant draw-triggered abilities in table order for this seat's draws.</summary>
        void IGoldfishDriver.CardsDrawn(int count)
        {
            if (!_game._hasOpponentDrawEvents)
            {
                return;
            }

            int active = Array.IndexOf(_game.Order, _game._active?.Position ?? Position);
            // Trigger controllers put their triggers on the stack in active-player order.
            for (int offset = TableSimulator.SeatCount - 1; offset >= 0; offset--)
            {
                Seat seat = _game.SeatAtOffset(active, offset);
                if (seat != this && seat.Player.HasOpponentDrawEvents)
                {
                    for (int i = 0; i < count && _game._queue.HasRoom; i++)
                    {
                        seat.Player.QueueTrigger(Trigger.OpponentDrawsCard, casterPosition: Position);
                    }
                }
            }
        }

        /// <summary>Resolves a supported opposing draw tax and its consequence when unpaid.</summary>
        internal void ResolveOpponentDrawTax(int payerPosition, int amount)
        {
            Seat payer = _game.Seats[payerPosition];
            if (payer.Loss is not null || !payer.Player.Mana.Pay(new Cost { Generic = amount }, reserve: payer.Player.Policy.TableReserve()))
            {
                Player.MakeTokens(GoldfishTokenType.Treasure, 1);
            }
        }

        int IGoldfishDriver.LivingOpponents => _game.Seats.Count(seat => seat != this && seat.Loss is null);
        bool IGoldfishDriver.HasPoisonedOpponent => _game.Seats.Any(seat => seat != this && seat.Loss is null && seat.Poison > 0);
        int IGoldfishDriver.Turn => _game.Turn;
        double IGoldfishDriver.Life => Life;
        bool IGoldfishDriver.Finished => Loss is not null || _game.Finished;

        /// <summary>Applies life changes and records lethal losses where the resolution requires them.</summary>
        void IGoldfishDriver.ChangeLife(double amount, bool checkForLoss)
        {
            _game.ChangeLife([new LifeChange(Position, amount, Position, TableLossCause.OwnLifePayment)]);
            if (checkForLoss)
            {
                _game._queue.Resolve();
            }
        }

        /// <summary>Routes discard events from this seat to the shared trigger queue.</summary>
        void IGoldfishDriver.CardsDiscarded(GoldfishPlayer player, int count) => _game.QueueTableDiscards(this, count);

        /// <summary>Applies the requested discard to each eligible opposing seat.</summary>
        void IGoldfishDriver.DiscardFromOpponents(int count) => _game.DiscardFromOpponents(this, count);

        int? IGoldfishDriver.ChooseDamageTarget() =>
            _game.OpponentWithHighestThreat(this, requireTargetable: true)?.Position
                ?? (_game.CanTargetPlayer(this, this) ? Position : null);

        void IGoldfishDriver.DealDamageAndGainLife(int target, int damage, int gain)
        {
            if (_game.CanTargetPlayer(this, _game.Seats[target]))
            {
                // Losing and regaining the last point of life here does not eliminate the player.
                var cause = Position == target ? TableLossCause.SelfDamage : TableLossCause.Drain;
                _game.ChangeLife([new LifeChange(target, -damage, Position, cause),
                    new LifeChange(Position, gain, Position, TableLossCause.OwnLifePayment)]);
            }
        }

        /// <summary>Applies self-inflicted damage and records its distinct loss cause.</summary>
        void IGoldfishDriver.DamageSelf(int amount) =>
            _game.ChangeLife([new LifeChange(Position, -amount, Position, TableLossCause.SelfDamage)]);

        /// <summary>Eliminates this seat after a failed draw from an empty library.</summary>
        void IGoldfishDriver.EmptyLibrary()
        {
            if (_game.StackPilot is { } pilot)
            {
                pilot.ObserveEmptyDraw(Position);
                return;
            }
            _game.Eliminate(this, TableLossCause.EmptyLibrary, Player.MillComboSource,
                byCombo: Player.MillComboSource is not null);
        }

        /// <summary>Mills living opposing seats for eligible entry triggers.</summary>
        void IGoldfishDriver.MillOpponents(int count) => _game.MillOpponents(this, count);
        /// <summary>Applies single-target or table-wide life loss for this seat's drain effect.</summary>
        int? IGoldfishDriver.DrainOpponents(bool singleTarget, int amount, int? casterPosition) =>
            _game.Drain(this, singleTarget, amount, casterPosition);
        /// <summary>Gives poison counters to eligible living opposing seats and credits poison losses.</summary>
        void IGoldfishDriver.PoisonOpponents(int amount, bool alreadyPoisoned) => _game.PoisonOpponents(this, amount, alreadyPoisoned);
        /// <summary>Resolves queued table effects once the poison effect and its other instructions are complete.</summary>
        void IGoldfishDriver.ResolvePoisonOutcome() => _game._queue.Resolve();

        internal int OwnTurns { get; set; }
        internal int? FirstCatalogComboAttemptTurn { get; private set; }

        // Record commitment before responses, including interrupted lines. A standalone finisher is not a catalog attempt.
        internal void RecordCatalogAttempt() => FirstCatalogComboAttemptTurn ??= OwnTurns;

        int IGoldfishDriver.OwnTurns => OwnTurns;
        bool IGoldfishDriver.ShouldHoldAnswers => OwnTurns >= 4;
        bool IGoldfishDriver.CanAttemptCombos => MainPhase;
        /// <summary>Resolves this seat's declared attackers against the table's eligible defenders.</summary>
        void IGoldfishDriver.Attack(GoldfishPlayer.Permanent[] attackers)
        {
            if (_game.StackPilot is null && _game.AnswerAttackTriggerCommanders(this, attackers))
            {
                attackers = attackers.Where(creature => !creature.Removed && !creature.Tapped
                    && creature.Creature && Player.Ready(creature)).ToArray();
            }

            if (!_game.Finished && Loss is null && attackers.Length > 0)
            {
                TableCombat.Attack(_game, this, attackers);
            }
        }
        /// <summary>Checks whether the creature could deal lethal damage to a living opponent.</summary>
        bool IGoldfishDriver.WouldAttackForLethal(GoldfishPlayer.Permanent permanent, int power) => false;
        internal int SpellsCountered { get; set; }
        internal int CounterspellsUsed { get; set; }
        /// <summary>Offers legal counters when the pending spell has no selected interaction target.</summary>
        bool IGoldfishDriver.AnswerSpell(GoldfishCard spell, bool commander) => _game.AnswerSpell(this, spell);
        /// <summary>Offers legal counters and protection for the pending spell's chosen target.</summary>
        bool IGoldfishDriver.AnswerSpell(GoldfishCard spell, bool commander, TableRemoval.Target target) =>
            _game.AnswerSpell(this, spell, target: target);
        /// <summary>Pays for and resolves the pieces of a supported combo for this seat.</summary>
        bool IGoldfishDriver.ResolveComboPieces(ReadOnlySpan<int> pending, List<GoldfishPlayer.Permanent>? boardPieces, ReadOnlySpan<int> tapPieces)
            => _game.ResolveComboPieces(this, pending, boardPieces, tapPieces);
        /// <summary>Runs the registered action only after checking the current board and costs.</summary>
        internal bool TryReplay(GoldfishComboPolicy.Loop loop, string payoff) => loop.Activate switch
        {
            GoldfishCard.EffectKind.DoubleCreatureCounters => _game.TryCounterDoubling(this, loop, payoff),
            GoldfishCard.EffectKind.SacrificeFoodForDraw => _game.TryFoodDraw(this, loop, payoff),
            GoldfishCard.EffectKind.SacrificeArtifactForCounter => loop.Pieces.Length == 2
                ? _game.TryInvestigateCounters(this, loop, payoff)
                : _game.TryResourceCounters(this, loop, payoff),
            _ => false,
        };

        /// <summary>Attempts to add a counter to a creature that can spend it to deal damage.</summary>
        internal void GrowCounterDamage() => _game.GrowCounterDamage(this);
        /// <summary>Attempts to remove counters to deal lethal damage.</summary>
        internal bool TryCounterDamageFinish() => _game.TryCounterDamageFinish(this);

        /// <summary>Attempts the enabled repeatable untap finish when its pieces remain legal.</summary>
        internal bool TryRepeatableUntapFinish() => _game._enableRepeatableUntapFinish && _game.TryRepeatableUntapFinish(this);
        internal int CombosStopped { get; set; }
        /// <summary>Records this seat as the winner of a completed immediate-win combo.</summary>
        void IGoldfishDriver.WinByCombo() => _game.WinByCombo(this);

        internal void LoseLifeDuringWinningAbility(int amount) =>
            _game.ChangeLife([new LifeChange(Position, -amount, Position, TableLossCause.OwnLifePayment)], checkForLoss: false);
        bool IGoldfishDriver.RequiresCastProgress => true;
        bool IGoldfishDriver.KeepsReserveUntapped => true;
        /// <summary>Tracks whether this seat is in its own main-phase action window.</summary>
        void IGoldfishDriver.SetMainPhase(bool active)
        {
            MainPhase = active;
            foreach (Seat seat in _game.Seats)
            {
                seat.Player.Mana.ClearFloating();
            }
        }

        /// <summary>Opens the modeled table action window after this seat draws for the turn.</summary>
        void IGoldfishDriver.AfterDraw()
        {
            if (Loss is null && !_game.Finished)
            {
                Player.Policy.CheckBoardCombo();
            }
        }

        /// <summary>Reports whether this table driver supports the card's interaction.</summary>
        bool IGoldfishDriver.SupportsInteraction(GoldfishCard card) => card.TableInteraction.IsSupported;
        /// <summary>Checks whether the card is playable for this seat in the current state.</summary>
        bool IGoldfishDriver.CanPlay(GoldfishCard card) =>
            (_game.StackPilot is not { UseCardModels: false } || card.IsPermanent)
            && (!TableCounterspell.IsCounter(card) || card.SpellMode is { HasRemoval: true })
            && (!GoldfishPolicy.IsHeldAnswer(card) || card.TableInteraction.IsSupported);

        /// <summary>Determines whether the pilot should consider reserving mana for this card.</summary>
        bool IGoldfishDriver.CanReserveFor(GoldfishCard card, int amount, int available) =>
            card.CombatResponse || TableCounterspell.IsSupported(card) || _game.CanReserveTargetedRemoval(this, card)
            || (card.SpellMode?.Action == GoldfishSpellAction.GrantDeathReturn
                && Player.Board.Any(piece => piece.Id >= Player.CommanderCount && IsCorePermanent(this, piece)
                    && Player.LegalSpellTarget(card, piece)))
            || (TableProtection.ProtectsPermanents(card) && Player.Board.Any(permanent => IsCorePermanent(this, permanent)));

        /// <summary>Finds a legal Cyclonic Rift overload interaction for the current table.</summary>
        TableRemoval.Target IGoldfishDriver.FindOverload(GoldfishCard card) =>
            CanCastInteraction && card.TableInteraction.OverloadCost is not null
                ? _game.FindOverload(this, card) : default;

        /// <summary>Selects the removal or sweep mode available for a spell this seat can cast.</summary>
        bool IGoldfishDriver.ChooseInteraction(GoldfishCard card, ref TableRemoval.Target target, bool paidSweep)
        {
            if (card.SpellMode is { HasRemoval: true })
            {
                if (target == default)
                {
                    target = FindRemoval(card);
                    if (target == default)
                    {
                        return Player.LegalSpellTarget(card, null);
                    }
                }
                if (target.Controller is not { } owner || target.Permanent is not { } victim
                    || !ReferenceEquals(owner.Game, Game) || target.Caster != this)
                {
                    return false;
                }
                var selected = target.Removal is { SelectedChoice: > 0 } && target.Removal.ModalSource?.SpellMode == card.SpellMode
                    ? target.Removal
                    : card.TableInteraction.ForTarget(owner, victim, this);
                if (selected == default)
                {
                    selected = card.TableInteraction.ForTarget(owner, victim, this, onlyEffective: false);
                }
                target = new TableRemoval.Target(owner, victim, selected, this);
                return target.IsModal && target.IsLegal;
            }
            if (target.Removal.Kind == TableRemoval.Kind.OpponentsBounce)
            {
                return target.Caster == this && card.TableInteraction.OverloadCost is not null;
            }

            if (card.TableInteraction.SubtypeSweep is not null)
            {
                if (target == default)
                {
                    return SelectSubtypeSweep(card.TableInteraction, out target);
                }
                // Payment can change the board. Preserve the choice made before paying.
                return target.Caster == this && target.Controller is null && target.Permanent is null
                    && (target.Removal with { ExcludeSubtype = false }) == card.TableInteraction;
            }

            if (card.TableInteraction.Kind == TableRemoval.Kind.Sweep)
            {
                return paidSweep || CanSweepWith(card.TableInteraction);
            }

            if (card.TableInteraction.Kind == TableRemoval.Kind.None)
            {
                return true;
            }

            if (target.Controller is null)
            {
                target = FindRemoval(card);
            }

            return target.Controller is not null;
        }

        /// <summary>Scores the current valid interaction for this seat's cast decision.</summary>
        int? IGoldfishDriver.InteractionScore(GoldfishCard card)
        {
            if (card.SpellMode is { HasRemoval: true } mode)
            {
                if (FindRemoval(card).Controller is not null)
                {
                    return 550;
                }
                return !Player.LegalSpellTarget(card, null) || (mode.LifeAtMost is int limit && Life > limit)
                    ? 0 : mode.Action == GoldfishSpellAction.Draw ? 500 : 300;
            }
            if (card.TableInteraction.SubtypeSweep is not null)
            {
                return SelectSubtypeSweep(card.TableInteraction, out _) ? 800 : 0;
            }
            if (card.TableInteraction.Kind == TableRemoval.Kind.Sweep)
            {
                return CanSweepWith(card.TableInteraction) ? 800 : 0;
            }

            if (card.TableInteraction.Kind != TableRemoval.Kind.None)
            {
                int score = card.TableInteraction.Kind == TableRemoval.Kind.PlayerBounce ? 800 : 550;
                return FindRemoval(card).Controller is null ? 0 : score;
            }

            return !card.IsPermanent && card.IsSweeper
                ? (Player.CreatureCount <= 1 && CanSweepWith(new(TableRemoval.Kind.Sweep, TableRemoval.Victims.Creature)) ? 800 : 0)
                : null;
        }

        internal bool SelectSubtypeSweep(TableRemoval.Interaction matching, out TableRemoval.Target choice,
            IReadOnlyList<GoldfishPlayer.Permanent>? comboPieces = null)
        {
            choice = default;
            if (!CanCastInteraction)
            {
                return false;
            }
            var other = matching with { ExcludeSubtype = true };
            bool requireAdvantage = comboPieces is null;
            if (comboPieces is { Count: > 0 })
            {
                bool losesFirst = comboPieces.Any(piece => matching.Matches(this, piece));
                bool losesSecond = comboPieces.Any(piece => other.Matches(this, piece));
                if (losesFirst || losesSecond)
                {
                    choice = new TableRemoval.Target(null, null, losesFirst ? other : matching, this);
                    return !(losesFirst && losesSecond);
                }
            }
            long first = _game.SweepValue(this, matching, requireAdvantage: requireAdvantage);
            long second = _game.SweepValue(this, other, requireAdvantage: requireAdvantage);
            if (requireAdvantage && first < 0 && second < 0)
            {
                return false;
            }
            choice = new TableRemoval.Target(null, null, first >= second ? matching : other, this);
            return true;
        }

        /// <summary>Applies the card's supported sweeper effects if its mode and timing qualify.</summary>
        void IGoldfishDriver.ResolveSweep(GoldfishCard card)
        {
            // The announced choice, including copies, resolves through TableRemoval.Target.
            if (card.TableInteraction is { Kind: TableRemoval.Kind.Sweep, SubtypeSweep: null } && Loss is null && !_game.Finished)
            {
                Sweep(card.TableInteraction);
            }
        }
        /// <summary>Counts a commander leaving this seat's battlefield.</summary>
        void IGoldfishDriver.RecordCommanderRemoval() => CommanderRemovals++;
    }

    /// <summary>Records a requested card placement for a controlled table replay.</summary>
    internal sealed record Placement(int Seat, string CardName, bool Present);

    internal const int EarlyDrawCount = 6;
    private readonly (Placement Request, int Seed, int Game)? _placement;
    private readonly GoldfishTriggerQueue _queue;
    private readonly bool _hasOpponentCastEvents;
    private readonly bool _hasOpponentDrawEvents;
    private readonly bool _hasCastingRestrictions;
    private readonly bool _enableRepeatableUntapFinish;
    private TableLoss? _lastLoss;
    private bool _lastLossWasFromCombo;
    private Seat? _active;
    private int _lastEndStepTurn = -1;

    /// <summary>Creates the seats and their players for a deterministic simulated table.</summary>
    internal TableGame(IReadOnlyList<GoldfishDeck> decks, int seed, int index, int[]? order = null,
        GoldfishScript? script = null, Placement? placement = null, bool enableRepeatableUntapFinish = false,
        GoldfishStackPilot? stackPilot = null)
    {
        if (placement is not null)
        {
            _placement = (placement, seed, index);
        }

        _enableRepeatableUntapFinish = enableRepeatableUntapFinish;
        StackPilot = stackPilot;
        _queue = new GoldfishTriggerQueue(shared: true, afterDrain: CheckOutcome, stackPilot: stackPilot);
        Seats = new Seat[TableSimulator.SeatCount];
        for (int position = 0; position < Seats.Length; position++)
        {
            Seats[position] = new Seat(this, decks[position], position, seed, index, script);
        }

        HasCreatureEntryRules = decks.Any(deck => deck.Facts.HasCreatureEntryRules);
        HasEntryReplacements = decks.Any(deck => deck.Facts.HasEntryReplacements);
        _hasOpponentCastEvents = Seats.Any(seat => seat.Player.HasOpponentCastEvents);
        HasEachEndStep = Seats.Any(seat => seat.Player.WatchesEachEndStep);
        _hasOpponentDrawEvents = Seats.Any(seat => seat.Player.HasOpponentDrawEvents);
        _hasCastingRestrictions = decks.Any(deck => deck.Facts.Cards.Any(card => card.CastingRestrictions.Count != 0));
        Order = order ?? Enumerable.Range(0, TableSimulator.SeatCount).ToArray();
        if (order is null)
        {
            PodRules.Stream(seed, index, PodRules.TableOrderStream).Shuffle(Order);
        }
        stackPilot?.Attach(this, decks);
    }

    internal GoldfishStackPilot? StackPilot { get; }

    internal bool HasCreatureEntryRules { get; }
    internal bool HasEntryReplacements { get; }
    internal bool HasEachEndStep { get; }
    internal Seat[] Seats { get; }
    internal int[] Order { get; }

    /// <summary>Returns the seat at an offset in circular turn order.</summary>
    internal Seat SeatAtOffset(int start, int offset) => Seats[Order[(start + offset) % TableSimulator.SeatCount]];

    internal void FireEndStep(Seat active)
    {
        _lastEndStepTurn = Turn;
        // The stack orders placements by controller. The legacy queue resolves in insertion order.
        int start = Array.IndexOf(Order, active.Position);
        for (int offset = TableSimulator.SeatCount - 1; offset >= 0; offset--)
        {
            var seat = SeatAtOffset(start, offset);
            if (seat.Loss is null && (seat == active || seat.Player.WatchesEachEndStep))
            {
                seat.Player.QueueTrigger(Trigger.EndStep, rivalEndStep: seat != active);
            }
        }
        _queue.Resolve();
    }
    internal int Turn { get; private set; }
    internal int SpellsCastThisTurn { get; private set; }
    internal int Round { get; private set; }
    internal bool Finished { get; private set; }
    internal bool ForcedLoopDraw { get; private set; }

    internal void DrawForMandatoryLoop()
    {
        if (!Finished)
        {
            ForcedLoopDraw = true;
            Finished = true;
        }
    }

    internal Seat? Winner { get; private set; }
    internal bool WonByCounterDamage { get; private set; }
    internal bool WonByRepeatableUntapFinish { get; private set; }
    internal bool Usable { get; private set; } = true;
    internal TableLossCause? WinCause => _lastLoss is { ResponsibleSeat: int source } && source == Winner?.Position
        ? (_lastLossWasFromCombo ? TableLossCause.Combo : _lastLoss.Cause) : null;


    /// <summary>Clear marked damage and expiring effects together before the cleanup checkpoint.</summary>
    internal void ExpireTurnEffects()
    {
        StackPilot?.ClearDamage();
        foreach (Seat seat in Seats)
        {
            seat.Player.ExpireTurnEffects();
            seat.Player.Mana.ClearFloating();
        }
    }

    /// <summary>Plays the game from the opening hands through elimination or the turn limit.</summary>
    internal void Run(CancellationToken cancellationToken, Action<Seat>? playTurn = null,
        Action<Seat, int>? recordEarly = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (playTurn is null)
        {
            StackPilot?.UseTablePolicy();
        }
        foreach (Seat seat in Seats)
        {
            seat.Player.Open();
        }

        if (_placement is { } placement && !PlaceCard(placement.Request, placement.Seed, placement.Game))
        {
            Usable = false;
            Finished = true;
            return;
        }

        if (recordEarly is not null)
        {
            RecordEarly(recordEarly);
        }

        for (int round = 1; round <= PodRules.TurnLimit && !Finished; round++)
        {
            Round = round;
            foreach (int position in Order)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Seat active = Seats[position];
                if (active.Loss is not null)
                {
                    continue;
                }

                _active = active;
                Turn++;
                SpellsCastThisTurn = 0;
                _queue.BeginTurn();
                StackPilot?.BeginTurn(position);
                foreach (Seat seat in Seats)
                {
                    seat.Player.BeginTurnState();
                }

                active.OwnTurns++;
                ReturnPhasedCreatures(active);
                var turnStack = playTurn is null || StackPilot is { UseCardModels: true } ? StackPilot : null;
                if (turnStack is null)
                {
                    active.Player.StartOwnTurn();
                }
                else
                {
                    // Untap grants no priority. Its pending triggers wait until upkeep.
                    turnStack.AdvanceTurnAction(active.Player.StartOwnTurn, GoldfishStackPilot.TurnStep.Upkeep);
                }
                if (!Finished && active.Loss is null)
                {
                    if (playTurn is null)
                    {
                        active.Player.PlayOwnTurn();
                    }
                    else
                    {
                        active.Player.Driver.SetMainPhase(true);
                        playTurn(active);
                    }
                    active.MainPhase = false;
                }

                if (active.Loss is not null && !Finished)
                {
                    if (turnStack is not null)
                    {
                        turnStack.FinishDepartedTurn();
                    }
                    else if (HasEachEndStep && _lastEndStepTurn != Turn)
                    {
                        // Legacy can lose the active seat during an end-step trigger itself.
                        FireEndStep(active);
                    }
                }
                if (!Finished && StackPilot is { UseCardModels: true })
                {
                    // The stack repeats the entire cleanup step after a priority window.
                    active.Player.DiscardToHandSize();
                }
                else
                {
                    ExpireTurnEffects();
                    if (!Finished && active.Loss is null)
                    {
                        active.Player.DiscardToHandSize();
                    }
                }

                _queue.Resolve();
                active.Player.FinishOwnTurn();
                foreach (Seat seat in Seats)
                {
                    if (seat.Loss is not null)
                    {
                        seat.Player.LeaveTable();
                    }
                }

                if (Finished)
                {
                    break;
                }
            }
        }

        Finished = true;
    }

    /// <summary>Places a selected library card for a controlled replay.</summary>
    private bool PlaceCard(Placement placement, int seed, int game)
    {
        GoldfishPlayer player = Seats[placement.Seat].Player;
        ReadOnlySpan<int> library = player.Library;
        int bottom = player.MulliganBottomCount;
        for (int index = bottom; index < library.Length; index++)
        {
            if (!string.Equals(player.Card(library[index]).Name, placement.CardName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Random random = PodRules.Stream(seed, game, PodRules.TablePlacementStream);
            // Why: The library's low indices are drawn last. An odd movable count rounds down.
            int target = placement.Present
                ? random.Next(library.Length - EarlyDrawCount, library.Length)
                : random.Next(bottom, bottom + (library.Length - bottom) / 2);
            player.SwapLibraryCards(index, target);
            return true;
        }

        return false;
    }

    /// <summary>Records the cards seen early by each seat for replay and threat analysis.</summary>
    private void RecordEarly(Action<Seat, int> record)
    {
        foreach (Seat seat in Seats)
        {
            GoldfishPlayer player = seat.Player;
            foreach (int id in player.Hand)
            {
                if (!player.Card(id).IsLand)
                {
                    record(seat, id);
                }
            }

            ReadOnlySpan<int> library = player.Library;
            for (int index = library.Length - 1; index >= library.Length - EarlyDrawCount; index--)
            {
                int id = library[index];
                if (!player.Card(id).IsLand)
                {
                    record(seat, id);
                }
            }
        }
    }

    /// <summary>Applies a group of life changes before checking the resulting losses.</summary>
    internal void ApplyLifeBatch(ReadOnlySpan<LifeChange> changes)
    {
        ChangeLife(changes);
        _queue.Resolve();
    }

    /// <summary>Applies life changes and records lethal losses where the resolution requires them.</summary>
    private void ChangeLife(ReadOnlySpan<LifeChange> changes, bool checkForLoss = true, bool byCombo = false)
    {
        StackPilot?.RequireActiveAction();
        foreach (LifeChange change in changes)
        {
            Seat seat = Seats[change.Seat];
            if (seat.Loss is not null || seat.ProtectedUntilUntap)
            {
                continue;
            }

            seat.Life += change.Amount;
            if (change.Amount > 0)
            {
                seat.Player.RecordModelLifeGain((int)change.Amount);
            }
            if (change.Amount > 0)
            {
                seat.Player.QueueTrigger(Trigger.LifeGained, amount: (int)change.Amount);
            }
            else if (change.Amount < 0)
            {
                foreach (int position in Order)
                {
                    if (position != change.Seat)
                    {
                        Seats[position].Player.QueueTrigger(Trigger.OpponentLifeLost, amount: (int)-change.Amount);
                    }
                }
            }
        }

        if (StackPilot is not null)
        {
            StackPilot.ObserveLife(changes, byCombo);
            return;
        }
        if (!checkForLoss)
        {
            return;
        }

        foreach (LifeChange change in changes)
        {
            Seat seat = Seats[change.Seat];
            if (seat.Loss is not null || seat.Life > 0 || change.Amount >= 0)
            {
                continue;
            }

            LifeChange cause = change;
            foreach (LifeChange candidate in changes)
            {
                if (candidate.Seat == change.Seat && candidate.Amount < 0 && (int)candidate.Cause < (int)cause.Cause)
                {
                    cause = candidate;
                }
            }

            Eliminate(seat, cause.Cause, cause.Source, byCombo);
        }
    }

    // Hexproof only stops opponents. Protection from everything also stops your own ability.
    internal bool CanTargetPlayer(Seat controller, Seat target) =>
        target == controller ? target.Loss is null && !target.ProtectedUntilUntap : CanShootPlayer(target);

    /// <summary>Makes eligible opponents lose life as part of a single-target or table-wide drain effect.</summary>
    private int? Drain(Seat controller, bool singleTarget, int amount, int? casterPosition)
    {
        Span<LifeChange> changes = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        int count = 0;
        if (singleTarget)
        {
            Seat? target = casterPosition is int position ? Seats[position] : OpponentWithHighestThreat(controller, requireTargetable: true);
            if (target is null || target.Loss is not null)
            {
                // The pilot's stored caster means “that player”. A fixed gain still applies.
                return StackPilot is not null && casterPosition.HasValue ? 0 : null;
            }

            changes[count++] = new LifeChange(target.Position, -amount, controller.Position, TableLossCause.Drain);
        }
        else
        {
            foreach (int position in Order)
            {
                if (position != controller.Position && Seats[position].Loss is null)
                {
                    changes[count++] = new LifeChange(position, -amount, controller.Position, TableLossCause.Drain);
                }
            }
        }

        ChangeLife(changes[..count]);
        return count * amount;
    }

    /// <summary>Applies a combat's accumulated life changes, deaths, and lethal conditions.</summary>
    internal void ResolveCombat(Seat attacker, Seat defender, int damage, int lifeGain, int defenderLifeGain, bool commanderLethal,
        List<GoldfishPlayer.Permanent>? attackingDeaths, List<GoldfishPlayer.Permanent>? defendingDeaths)
    {
        // A dying source on an earlier seat must not resolve until all simultaneous deaths are complete.
        using var deathsPending = DeferTriggers();
        ChangeLife([new(attacker.Position, lifeGain, attacker.Position, TableLossCause.Combat),
            new(defender.Position, defenderLifeGain, defender.Position, TableLossCause.Combat),
            new(defender.Position, -damage, attacker.Position, TableLossCause.Combat)], checkForLoss: false);

        if (attackingDeaths is not null)
        {
            attacker.Player.QueueCreatureDeaths(attackingDeaths);
        }
        if (defendingDeaths is not null)
        {
            defender.Player.QueueCreatureDeaths(defendingDeaths);
        }
        RemoveDeaths(attacker, attackingDeaths);
        RemoveDeaths(defender, defendingDeaths);

        if (StackPilot is not null)
        {
            // Ordinary lethal damage is checked alongside the other losses before triggers are placed.
            if (defender.Life > 0 && (commanderLethal || defender.Poison >= PodRules.LethalPoison))
            {
                Eliminate(defender, commanderLethal ? TableLossCause.CommanderDamage : TableLossCause.Poison, attacker.Position);
                CheckOutcome();
            }
            return;
        }

        if (defender.Life <= 0 || commanderLethal || defender.Poison >= PodRules.LethalPoison)
        {
            Eliminate(defender, defender.Life <= 0 ? TableLossCause.Combat
                : commanderLethal ? TableLossCause.CommanderDamage : TableLossCause.Poison, attacker.Position);
            defender.Player.LeaveTable();
        }
    }

    /// <summary>Finds a legal Cyclonic Rift overload interaction for the current table.</summary>
    private TableRemoval.Target FindOverload(Seat caster, GoldfishCard spell)
    {
        int opposingNonlands = AnsweringSeats(caster).Sum(seat => seat.Player.Board.Count(permanent => !permanent.Land));
        if (opposingNonlands == 0 || (opposingNonlands == 1 && TableRemoval.Find(this, caster, spell).Controller is not null))
        {
            return default;
        }

        return new TableRemoval.Target(null, null, new(TableRemoval.Kind.OpponentsBounce), caster);
    }

    /// <summary>Returns the living opponents' eligible nonland permanents to hand.</summary>
    private void ReturnOpposingNonlands(Seat caster)
    {
        foreach (Seat opponent in AnsweringSeats(caster))
        {
            if (opponent.Player.ReturnNonlandsToHand())
            {
                opponent.SweepersSuffered++;
            }
        }

        caster.SweepersCast++;
    }

    /// <summary>Compares the caster's board with the opposing boards affected by a sweep.</summary>
    internal bool IsVariableSweepWorthwhile(Seat caster, GoldfishCard spell, int x) =>
        IsSweepWorthwhile(caster, default, spell, x);

    private bool WouldDieInSweep(Seat seat, GoldfishPlayer.Permanent creature, GoldfishEffects.BoardStats stats,
        GoldfishCard spell, int x)
    {
        if (!creature.Creature || creature.Removed)
        {
            return false;
        }
        int toughness = stats.Toughness(creature);
        int marked = StackPilot?.MarkedDamage(creature) ?? creature.LegacyDamage;
        if (spell.VariableSweep!.Effect == GoldfishSweepEffect.DamageEachCreatureAndPlayer)
        {
            if (!GoldfishCounterEngineCards.CanReceiveSpellDamage(seat.Player, spell, creature))
            {
                return false;
            }
            marked += x;
        }
        else
        {
            toughness -= x;
        }
        return toughness <= 0 || marked >= toughness && !TableProtection.IsIndestructible(seat.Player, creature);
    }

    private bool IsSweepWorthwhile(Seat caster, TableRemoval.Interaction removal, GoldfishCard? variableSpell = null, int x = 0) =>
        SweepValue(caster, removal, variableSpell, x) >= 0;

    // A combo needs a legal mode even when neither group meets the normal two-to-one threshold.
    private long SweepValue(Seat caster, TableRemoval.Interaction removal, GoldfishCard? variableSpell = null, int x = 0,
        bool requireAdvantage = true)
    {
        int ownPower = 0;
        int enemyPower = 0;
        bool enemyVictim = false;
        foreach (Seat seat in Seats)
        {
            if (seat.Loss is not null)
            {
                continue;
            }

            var stats = new GoldfishEffects.BoardStats(seat.Player);
            foreach (GoldfishPlayer.Permanent permanent in seat.Player.Board)
            {
                if (variableSpell is null
                    ? !removal.Matches(seat, permanent, stats: stats)
                    : !WouldDieInSweep(seat, permanent, stats, variableSpell, x))
                {
                    continue;
                }

                int power = permanent.Creature ? Math.Max(0, stats.Power(permanent)) : 0;
                if (seat == caster)
                {
                    ownPower += power;
                }
                else
                {
                    enemyVictim = true;
                    enemyPower += power;
                }
            }
        }

        return !requireAdvantage || (enemyVictim && enemyPower >= 2L * ownPower) ? (long)enemyPower - ownPower : -1;
    }

    /// <summary>Holds the shared trigger queue until all seats have completed a simultaneous event.</summary>
    internal GoldfishTriggerQueue.RuleScope DeferTriggers() => _queue.DeferUntilRuleCompletes();

    /// <summary>Applies one announced X to the creatures and players present on resolution.</summary>
    internal void ResolveVariableSweep(Seat caster, GoldfishCard spell, bool damage, int x)
    {
        using var deathsPending = DeferTriggers();
        var victims = new List<GoldfishPlayer.Permanent>?[TableSimulator.SeatCount];
        Span<LifeChange> changes = stackalloc LifeChange[TableSimulator.SeatCount];
        int count = 0;
        foreach (int position in Order)
        {
            Seat seat = Seats[position];
            if (seat.Loss is not null)
            {
                continue;
            }
            var deaths = seat.Player.ApplyCreatureSweep(spell, damage, x, StackPilot);
            if (deaths is not null)
            {
                seat.SweepersSuffered++;
                if (StackPilot is null)
                {
                    victims[position] = deaths;
                }
            }
            if (damage && !seat.ProtectedUntilUntap)
            {
                var cause = seat == caster ? TableLossCause.SelfDamage : TableLossCause.Drain;
                changes[count++] = new LifeChange(position, -x, caster.Position, cause);
            }
        }

        caster.SweepersCast++;
        // In the legacy scheduler all listeners must see the same pre-death battlefield.
        foreach (int position in Order)
        {
            if (victims[position] is { } dying)
            {
                Seats[position].Player.QueueCreatureDeaths(dying);
            }
        }
        foreach (int position in Order)
        {
            if (victims[position] is { } dying)
            {
                Seats[position].Player.PutInGraveyard(dying);
            }
        }
        if (count > 0)
        {
            ChangeLife(changes[..count]);
        }
    }

    /// <summary>Applies the selected sweeper to the relevant table permanents.</summary>
    private void Sweep(Seat caster, TableRemoval.Interaction removal)
    {
        using var deathsPending = DeferTriggers();
        var victims = new List<GoldfishPlayer.Permanent>?[TableSimulator.SeatCount];
        foreach (int position in Order)
        {
            Seat seat = Seats[position];
            if (seat.Loss is not null)
            {
                continue;
            }

            foreach (GoldfishPlayer.Permanent permanent in seat.Player.Board)
            {
                if (removal.Matches(seat, permanent))
                {
                    (victims[position] ??= []).Add(permanent);
                }
            }

            if (!removal.Exile && victims[position] is { } dying)
            {
                seat.Player.QueueCreatureDeaths(dying.Where(permanent => permanent.Creature).ToArray());
            }
        }

        caster.SweepersCast++;
        foreach (int position in Order)
        {
            if (victims[position] is { } dying)
            {
                Seat seat = Seats[position];
                seat.SweepersSuffered++;
                RemoveDeaths(seat, dying, removal.Exile);
            }
        }
    }

    /// <summary>Removes the creatures marked to die together.</summary>
    private static void RemoveDeaths(Seat seat, List<GoldfishPlayer.Permanent>? deaths, bool exile = false)
    {
        if (deaths is null)
        {
            return;
        }

        if (exile)
        {
            seat.Player.DetachDepartingPairs(deaths);
            foreach (GoldfishPlayer.Permanent permanent in deaths)
            {
                seat.Player.RemoveFromBoard(permanent);
            }
        }
        else
        {
            seat.Player.PutInGraveyard(deaths);
        }
    }

    /// <summary>Chooses the living opponent with the highest estimated board threat.</summary>
    internal Seat? OpponentWithHighestThreat(Seat controller, bool requireTargetable = false)
    {
        Seat? target = null;
        int best = int.MinValue;
        int index = Array.IndexOf(Order, controller.Position);
        for (int offset = 1; offset < TableSimulator.SeatCount; offset++)
        {
            Seat seat = SeatAtOffset(index, offset);
            if (seat.Loss is not null || (requireTargetable && !CanShootPlayer(seat)))
            {
                continue;
            }

            int threat = Threat(seat);

            if (threat > best)
            {
                target = seat;
                best = threat;
            }
        }

        return target;
    }

    /// <summary>Estimates the pressure presented by the seat's battlefield.</summary>
    internal static int Threat(Seat seat)
    {
        int threat = seat.Player.Policy.HasNearCombo ? 10 : 0;
        var stats = new GoldfishEffects.BoardStats(seat.Player);
        foreach (GoldfishPlayer.Permanent permanent in seat.Player.Board)
        {
            threat += permanent.Creature ? stats.Power(permanent) : 0;
            threat += seat.Player.IsCommander(permanent.Id) ? 5 : 0;
        }

        return threat;
    }

    /// <summary>Gives poison counters to eligible living opposing seats and credits poison losses.</summary>
    private void PoisonOpponents(Seat source, int amount, bool alreadyPoisoned)
    {
        foreach (Seat seat in Seats)
        {
            if (seat == source || seat.Loss is not null || (alreadyPoisoned && seat.Poison == 0))
            {
                continue;
            }

            seat.Poison += amount;
            if (seat.Poison >= PodRules.LethalPoison)
            {
                if (StackPilot is null)
                {
                    Eliminate(seat, TableLossCause.Poison, source.Position);
                }
                else
                {
                    // Finish resolving the current object before checking all players for losses.
                    seat.LethalPoisonSource ??= source.Position;
                }
            }
        }
    }

    /// <summary>Records a seat's first loss together with its cause and responsible seat.</summary>
    private void Eliminate(Seat seat, TableLossCause cause, int? source, bool byCombo = false)
    {
        if (seat.Loss is null)
        {
            _lastLoss = seat.Loss = new TableLoss(cause, source, 1);
            _lastLossWasFromCombo = byCombo;
        }
    }

    internal void StopStackPilot()
    {
        Usable = false;
        Finished = true;
    }

    /// <summary>Apply one simultaneous loss wave at a stack checkpoint.</summary>
    internal bool CheckStackLosses(ReadOnlySpan<LifeChange> causes, int emptyDraws)
    {
        bool changed = false;
        foreach (Seat seat in Seats)
        {
            if (seat.Loss is null && seat.Life <= 0)
            {
                var cause = causes[seat.Position];
                Eliminate(seat, cause.Cause, cause.Source, cause.ByCombo);
                changed = true;
            }
            else if (seat.Loss is null && seat.Poison >= PodRules.LethalPoison)
            {
                Eliminate(seat, TableLossCause.Poison, seat.LethalPoisonSource);
                changed = true;
            }
            else if (seat.Loss is null && (emptyDraws & (1 << seat.Position)) != 0)
            {
                Eliminate(seat, TableLossCause.EmptyLibrary, seat.Player.MillComboSource,
                    byCombo: seat.Player.MillComboSource is not null);
                changed = true;
            }
        }
        if (changed)
        {
            CheckOutcome();
        }
        return changed;
    }

    /// <summary>Checks whether a winner or terminal table state has been reached.</summary>
    private void CheckOutcome()
    {
        Seat? survivor = null;
        foreach (Seat seat in Seats)
        {
            if (seat.Loss is not null)
            {
                continue;
            }

            if (survivor is not null)
            {
                return;
            }

            survivor = seat;
        }

        Winner = survivor;
        Finished = true;
    }
}
