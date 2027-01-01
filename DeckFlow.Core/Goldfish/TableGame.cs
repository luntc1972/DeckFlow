using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Owns the seats, turn order, shared triggers, and outcome of one simulated table game.</summary>
internal sealed partial class TableGame
{
    /// <summary>Describes a life change and the seat and effect responsible for it.</summary>
    internal readonly record struct LifeChange(int Seat, double Amount, int? Source, TableLossCause Cause);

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

        /// <summary>Whether sweep leave models are still being applied to the table.</summary>
        internal bool DefersSweepTriggers => _game._defersSweepTriggers;
        internal int Position { get; }
        internal GoldfishPlayer Player { get; }
        internal double Life { get; set; } = PodRules.StartingLife;
        internal int Poison { get; set; }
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

        /// <summary>Checks the spell's origin and counts earlier planned casts toward turn limits.</summary>
        bool IGoldfishDriver.MayCastSpell(GoldfishCard spell, bool fromHand,
            (int Spells, int Noncreature, int Nonartifact) earlier, ReadOnlySpan<GoldfishPlayer.Permanent> sacrificed) =>
            _game.MayCastUnderTableRules(this, spell, fromHand, earlier, sacrificed);

        /// <summary>Queues opposing reactions to this seat casting a spell.</summary>
        void IGoldfishDriver.SpellCast()
        {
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

        /// <summary>Counts the other seats still in the game.</summary>
        int IGoldfishDriver.LivingOpponents
        {
            get
            {
                int count = 0;
                foreach (Seat seat in _game.Seats)
                {
                    if (seat != this && seat.Loss is null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        int IGoldfishDriver.Turn => _game.Turn;
        double IGoldfishDriver.Life => Life;
        bool IGoldfishDriver.Finished => Loss is not null || _game.Finished;

        /// <summary>Applies life changes and records lethal losses where the resolution requires them.</summary>
        void IGoldfishDriver.ChangeLife(double amount, bool checkForLoss)
        {
            _game.ChangeLife([new LifeChange(Position, amount, Position, TableLossCause.OwnLifePayment)]);
            if (checkForLoss)
            {
                _game.ResolveSweepAwareTriggers();
            }
        }

        /// <summary>Routes discard events from this seat to the shared trigger queue.</summary>
        void IGoldfishDriver.CardsDiscarded(GoldfishPlayer player, int count) => _game.QueueTableDiscards(this, count);

        /// <summary>Applies the requested discard to each eligible opposing seat.</summary>
        void IGoldfishDriver.DiscardFromOpponents(int count) => _game.DiscardFromOpponents(this, count);

        /// <summary>Selects the opposing seat for a targeted discard payoff.</summary>
        int? IGoldfishDriver.DiscardDamageTarget() => _game.OpponentWithHighestThreat(this)?.Position;

        /// <summary>Applies self-inflicted damage and records its distinct loss cause.</summary>
        void IGoldfishDriver.DamageSelf(int amount) =>
            _game.ChangeLife([new LifeChange(Position, -amount, Position, TableLossCause.SelfDamage)]);

        /// <summary>Eliminates this seat after a failed draw from an empty library.</summary>
        void IGoldfishDriver.EmptyLibrary() => _game.Eliminate(this, TableLossCause.EmptyLibrary, Player.MillComboSource,
            byCombo: Player.MillComboSource is not null);
        /// <summary>Mills living opposing seats for eligible Altar of the Brood triggers.</summary>
        void IGoldfishDriver.MillAltarOpponents(int count) => _game.MillAltarOpponents(this, count);
        /// <summary>Applies single-target or table-wide life loss for this seat's drain effect.</summary>
        int? IGoldfishDriver.DrainOpponents(bool singleTarget, int amount, int? casterPosition) =>
            _game.Drain(this, singleTarget, amount, casterPosition);
        /// <summary>Gives poison counters to eligible living opposing seats and credits poison losses.</summary>
        void IGoldfishDriver.PoisonOpponents(int amount, bool alreadyPoisoned) => _game.PoisonOpponents(this, amount, alreadyPoisoned);

        /// <summary>Whether another living seat already has poison.</summary>
        bool IGoldfishDriver.HasPoisonedOpponent =>
            _game.Seats.Any(seat => seat != this && seat.Loss is null && seat.Poison != 0);
        /// <summary>Resolves queued table effects once the poison effect and its other instructions are complete.</summary>
        void IGoldfishDriver.ResolvePoisonOutcome() => _game.ResolveSweepAwareTriggers();

        internal int OwnTurns { get; set; }
        internal int? FirstCatalogComboAttemptTurn { get; set; }
        int IGoldfishDriver.OwnTurns => OwnTurns;
        bool IGoldfishDriver.ShouldHoldAnswers => OwnTurns >= 4;
        bool IGoldfishDriver.CanAttemptCombos => MainPhase;
        /// <summary>Resolves this seat's declared attackers against the table's eligible defenders.</summary>
        void IGoldfishDriver.Attack(GoldfishPlayer.Permanent[] attackers)
        {
            if (_game.AnswerAttackTriggerCommanders(this, attackers))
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
        /// <summary>Attempts a table combo using its selected payoff.</summary>
        internal bool TryComboPayoff(GoldfishCombos.Attempt attempt) => attempt.Kind switch
        {
            GoldfishCombos.AttemptKind.BillLonis => _game.TryBillLonisPayoff(this, attempt.Combo, attempt.Payoff!),
            GoldfishCombos.AttemptKind.TookVending => _game.TryTookVendingPayoff(this, attempt.Payoff!),
            GoldfishCombos.AttemptKind.ArtifactEngine => IsVendingExtruderLoop(attempt.Combo)
                ? _game.TryVendingExtruderPayoff(this, attempt.Payoff!)
                : _game.TryLonisExtruderPayoff(this, attempt.Payoff!),
            _ => false,
        };

        /// <summary>Attempts to add a counter to an eligible Walking Ballista.</summary>
        internal void GrowWalkingBallista() => _game.GrowWalkingBallista(this);
        /// <summary>Attempts to remove counters from Walking Ballista for a verified lethal finish.</summary>
        internal bool TryWalkingBallistaFinish() => _game.TryWalkingBallistaFinish(this);

        /// <summary>Attempts the enabled repeatable untap finish when its pieces remain legal.</summary>
        internal bool TryRepeatableUntapFinish() => _game._enableRepeatableUntapFinish && _game.TryRepeatableUntapFinish(this);
        internal int CombosStopped { get; set; }
        /// <summary>Records this seat as the winner of a completed immediate-win combo.</summary>
        void IGoldfishDriver.WinByCombo() => _game.WinByCombo(this);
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
        bool IGoldfishDriver.SupportsInteraction(GoldfishCard card) =>
            TableRemoval.SupportsInteraction(card);
        /// <summary>Checks whether the card is playable for this seat in the current state.</summary>
        bool IGoldfishDriver.CanPlay(GoldfishCard card) =>
            card.TableInteraction.Fallback != TableRemoval.Modal.None || TableChosenSweep.IsSpecial(card)
            || (!TableCounterspell.IsCounter(card) && (!GoldfishPolicy.IsHeldAnswer(card) || card.TableInteraction.IsSupported));

        /// <summary>Determines whether the pilot should consider reserving mana for this card.</summary>
        bool IGoldfishDriver.CanReserveFor(GoldfishCard card, int amount, int available) =>
            TableCounterspell.IsSupported(card) || _game.CanReserveTargetedRemoval(this, card)
            || (IsExactHeroicIntervention(card) && Player.Board.Any(permanent => IsCorePermanent(this, permanent)));

        /// <summary>Finds a legal Cyclonic Rift overload interaction for the current table.</summary>
        TableRemoval.Target IGoldfishDriver.FindOverload(GoldfishCard card) =>
            CanCastInteraction && card.TableInteraction.OverloadCost is not null
                ? _game.FindOverload(this, card) : default;

        /// <summary>Selects the removal or sweep mode available for a spell this seat can cast.</summary>
        bool IGoldfishDriver.ChooseInteraction(GoldfishCard card, ref TableRemoval.Target target, bool paidSweep)
        {
            if (target.Removal.Kind == TableRemoval.Kind.OpponentsBounce)
            {
                return target.Caster == this && card.TableInteraction.OverloadCost is not null;
            }

            if (TableChosenSweep.IsSpecial(card))
            {
                target = TableChosenSweep.Choose(this, card);
                return target.Caster is not null;
            }

            if (card.TableInteraction.Kind == TableRemoval.Kind.Sweep)
            {
                return paidSweep || CanSweepWith(card.TableInteraction);
            }

            if (card.TableInteraction.Kind == TableRemoval.Kind.None
                || (card.TableInteraction.Kind == TableRemoval.Kind.Unsupported && Player.RitualForecast(card).Amount > 0))
            {
                return true;
            }

            if (target.Controller is null)
            {
                target = FindRemoval(card);
            }

            return target.Controller is not null || CanUseModalFallback(card);
        }

        /// <summary>Checks whether the fallback is valuable in the current table state.</summary>
        private bool CanUseModalFallback(GoldfishCard card) => card.TableInteraction.Fallback switch
        {
            TableRemoval.Modal.DrawTwo => true,
            TableRemoval.Modal.GainFour => Life <= 10,
            _ => false,
        };

        /// <summary>Scores the current valid interaction for this seat's cast decision.</summary>
        int? IGoldfishDriver.InteractionScore(GoldfishCard card, TableRemoval.Target? target)
        {
            if (TableChosenSweep.IsSpecial(card))
            {
                return TableChosenSweep.Choose(this, card).Caster is null ? 0 : 800;
            }

            if (card.TableInteraction.Kind == TableRemoval.Kind.Sweep)
            {
                return target.HasValue || CanSweepWith(card.TableInteraction) ? 800 : 0;
            }

            if (card.TableInteraction.Kind != TableRemoval.Kind.None)
            {
                int score = card.TableInteraction.Kind == TableRemoval.Kind.PlayerBounce ? 800 : 550;
                return (target ?? FindRemoval(card)).Controller is not null ? score : CanUseModalFallback(card) ? 500 : 0;
            }

            return !card.IsPermanent && card.IsSweeper
                ? (Player.CreatureCount <= 1 && CanSweepWith(new(TableRemoval.Kind.Sweep, TableRemoval.Victims.Creature)) ? 800 : 0)
                : null;
        }

        /// <summary>Applies the card's supported sweeper effects if its mode and timing qualify.</summary>
        void IGoldfishDriver.ResolveSweep(GoldfishCard card)
        {
            if (card.TableInteraction.Kind == TableRemoval.Kind.Sweep && !TableChosenSweep.IsSpecial(card)
                && Loss is null && !_game.Finished)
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
    private bool _defersSweepTriggers;
    private readonly bool _hasOpponentCastEvents;
    private readonly bool _hasOpponentDrawEvents;

    /// <summary>Whether any seat can drain the player casting a spell.</summary>
    internal bool HasForecastCastDrains { get; }

    /// <summary>Whether any seat can drain a rival on a draw.</summary>
    internal bool HasForecastDrawDrains { get; }

    /// <summary>Whether any seat can react to a rival's discard.</summary>
    internal bool HasForecastDiscardDrains { get; }

    /// <summary>Whether any seat can react to life it gains.</summary>
    internal bool HasForecastLifeGainReactions { get; }

    /// <summary>Whether any seat can react to creature deaths.</summary>
    internal bool HasForecastDeathReactions { get; }

    /// <summary>Whether any seat can drain a rival when a creature enters.</summary>
    internal bool HasForecastRivalEntryReactions { get; }

    /// <summary>Whether any seat can drain a rival when it draws a gifted card.</summary>
    internal bool HasForecastGiftDrawReactions { get; }

    /// <summary>Whether any seat uses the table-only draw rules dispatched alongside card models.</summary>
    internal bool HasOpponentDrawRules { get; }

    /// <summary>Whether any seat has a card that listens for opponents searching their libraries.</summary>
    internal bool HasOpponentSearchEvents { get; }

    /// <summary>Whether any seat watches upkeep on other seats' turns.</summary>
    internal bool HasAnyPlayerUpkeepEvents { get; }

    /// <summary>Whether any deck watches rival end steps.</summary>
    internal bool HasAnyPlayerEndStepEvents { get; }

    /// <summary>Whether any deck needs to count real draws and land entries across all seats.</summary>
    internal bool HasEndStepOpponentCounts { get; }

    /// <summary>Whether any seat watches creatures entering under other seats' control.</summary>
    internal bool HasAnyPlayerCreatureEntryEvents { get; }

    private readonly bool _hasCastingRestrictions;
    private readonly bool _enableRepeatableUntapFinish;
    private TableLoss? _lastLoss;
    private bool _lastLossWasFromCombo;
    private Seat? _active;

    /// <summary>Creates the seats and their players for a deterministic simulated table.</summary>
    internal TableGame(IReadOnlyList<GoldfishDeck> decks, int seed, int index, int[]? order = null,
        GoldfishScript? script = null, Placement? placement = null, bool enableRepeatableUntapFinish = false)
    {
        if (placement is not null)
        {
            _placement = (placement, seed, index);
        }

        _enableRepeatableUntapFinish = enableRepeatableUntapFinish;
        _queue = new GoldfishTriggerQueue(shared: true, afterDrain: CheckOutcome);
        HasAnyPlayerEndStepEvents = decks.Any(deck => deck.Facts.HasAnyPlayerEndStepEvents);
        HasEndStepOpponentCounts = decks.Any(deck => deck.Facts.HasEndStepOpponentCounts);
        Seats = new Seat[TableSimulator.SeatCount];
        for (int position = 0; position < Seats.Length; position++)
        {
            Seats[position] = new Seat(this, decks[position], position, seed, index, script);
        }

        _hasOpponentCastEvents = Seats.Any(seat => seat.Player.HasOpponentCastEvents);
        _hasOpponentDrawEvents = Seats.Any(seat => seat.Player.HasOpponentDrawEvents);
        HasOpponentSearchEvents = decks.Any(deck => deck.Facts.HasOpponentSearchEvents);
        HasAnyPlayerUpkeepEvents = decks.Any(deck => deck.Facts.HasAnyPlayerUpkeepEvents);
        HasAnyPlayerCreatureEntryEvents = decks.Any(deck => deck.Facts.HasAnyPlayerCreatureEntryEvents);
        HasOpponentDrawRules = decks.Any(deck => deck.Facts.HasOpponentDrawRules || deck.Facts.HasOpponentSecondDrawRules);
        HasForecastRivalEntryReactions = Seats.Any(seat => seat.Player.ForecastsRivalEntry);
        HasForecastDeathReactions = Seats.Any(seat => seat.Player.ForecastsDeaths);
        HasForecastLifeGainReactions = Seats.Any(seat => seat.Player.ForecastsLifeGainReaction);
        HasForecastGiftDrawReactions = Seats.Any(seat => seat.Player.ForecastsGiftDrawReaction);
        HasForecastCastDrains = Seats.Any(seat => seat.Player.ForecastsRivalCastDrain);
        HasForecastDrawDrains = Seats.Any(seat => seat.Player.ForecastsRivalDrawDrain);
        HasForecastDiscardDrains = Seats.Any(seat => seat.Player.ForecastsRivalDiscardDrain);
        _hasCastingRestrictions = decks.Any(deck => deck.Facts.Cards.Any(card => card.CastingRestriction != GoldfishCastingRestrictions.Rule.None));
        Order = order ?? Enumerable.Range(0, TableSimulator.SeatCount).ToArray();
        if (order is null)
        {
            PodRules.Stream(seed, index, PodRules.TableOrderStream).Shuffle(Order);
        }
    }

    internal Seat[] Seats { get; }
    internal int[] Order { get; }

    /// <summary>Returns the seat at an offset in circular turn order.</summary>
    internal Seat SeatAtOffset(int start, int offset) => Seats[Order[(start + offset) % TableSimulator.SeatCount]];
    internal int Turn { get; private set; }
    internal int Round { get; private set; }
    internal bool Finished { get; private set; }
    internal Seat? Winner { get; private set; }
    internal bool WonByWalkingBallista { get; private set; }
    internal bool WonByRepeatableUntapFinish { get; private set; }
    internal bool Usable { get; private set; } = true;
    internal TableLossCause? WinCause => _lastLoss is { ResponsibleSeat: int source } && source == Winner?.Position
        ? (_lastLossWasFromCombo ? TableLossCause.Combo : _lastLoss.Cause) : null;


    /// <summary>Plays the game from the opening hands through elimination or the turn limit.</summary>
    internal void Run(CancellationToken cancellationToken, Action<Seat>? playTurn = null,
        Action<Seat, int>? recordEarly = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
                _queue.BeginTurn();
                foreach (Seat seat in Seats)
                {
                    seat.Player.BeginTurnState();
                }

                active.OwnTurns++;
                ReturnPhasedCreatures(active);
                active.Player.StartOwnTurn();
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

                foreach (Seat seat in Seats)
                {
                    seat.Player.EndTurnState();
                    seat.Player.Mana.ClearFloating();
                }

                if (active.Loss is null)
                {
                    active.Player.DiscardToHandSize();
                }

                _queue.Resolve();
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

    /// <summary>Grand Abolisher shuts off opposing spells during its controller's turn.</summary>
    internal bool SpellLocked(Seat caster) => _active is { } active && active != caster && active.Loss is null
        && active.Player.Board.Exists(p => p.Card.Name == "Grand Abolisher");

    /// <summary>Applies a group of life changes before checking the resulting losses.</summary>
    internal void ApplyLifeBatch(ReadOnlySpan<LifeChange> changes)
    {
        ChangeLife(changes);
        _queue.Resolve();
    }

    /// <summary>Applies life changes and records lethal losses where the resolution requires them.</summary>
    private void ChangeLife(ReadOnlySpan<LifeChange> changes, bool checkForLoss = true, bool byCombo = false)
    {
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

    /// <summary>Makes eligible opponents lose life as part of a single-target or table-wide drain effect.</summary>
    private int? Drain(Seat controller, bool singleTarget, int amount, int? casterPosition)
    {
        Span<LifeChange> changes = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        int count = 0;
        if (singleTarget)
        {
            Seat? target = casterPosition is int position ? Seats[position] : OpponentWithHighestThreat(controller);
            if (target is null || target.Loss is not null)
            {
                return null;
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

        if (defender.Life <= 0 || commanderLethal || defender.Poison >= PodRules.LethalPoison)
        {
            Eliminate(defender, defender.Life <= 0 ? TableLossCause.Combat
                : commanderLethal ? TableLossCause.CommanderDamage : TableLossCause.Poison, attacker.Position);
            defender.Player.LeaveTable();
        }
        _queue.Resolve();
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
            GoldfishPlayer.Permanent[] returned = opponent.Player.Board.Where(permanent => !permanent.Land).ToArray();
            foreach (GoldfishPlayer.Permanent permanent in returned)
            {
                opponent.Player.ReturnToHand(permanent);
            }

            if (returned.Length > 0)
            {
                opponent.SweepersSuffered++;
            }
        }

        caster.SweepersCast++;
    }

    /// <summary>Compares the caster's board with the opposing boards affected by a sweep.</summary>
    private bool IsSweepWorthwhile(Seat caster, TableRemoval.Interaction removal)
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
                if (!removal.Matches(seat, permanent, stats: stats))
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

        return enemyVictim && enemyPower >= 2L * ownPower;
    }

    /// <summary>Applies the selected sweeper to the relevant table permanents.</summary>
    private void Sweep(Seat caster, TableRemoval.Interaction removal)
    {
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
                if (removal.Exile)
                {
                    foreach (GoldfishPlayer.Permanent permanent in dying)
                    {
                        seat.Player.RemoveFromBoard(permanent);
                    }
                }
                else
                {
                    seat.Player.MoveDeathsToGraveyard(dying);
                }
            }
        }

        if (!removal.Exile)
        {
            ResolveSweepLeaves(victims);
        }
        ResolveSweepAwareTriggers();
    }

    /// <summary>Drains the shared queue once all sweep leave models have run.</summary>
    private void ResolveSweepAwareTriggers()
    {
        if (!_defersSweepTriggers)
        {
            _queue.Resolve();
        }
    }

    /// <summary>Runs sweep leave models after all seats have moved their dying permanents.</summary>
    private void ResolveSweepLeaves(List<GoldfishPlayer.Permanent>?[] victims)
    {
        // Leave models can draw or discard. Keep queued death draws behind the hand exchange.
        bool alreadyDeferred = _defersSweepTriggers;
        _defersSweepTriggers = true;
        try
        {
            foreach (int position in Order)
            {
                Seat seat = Seats[position];
                if (victims[position] is { } dying)
                {
                    for (int i = 0; i < dying.Count && seat.Loss is null; i++)
                    {
                        seat.Player.LeaveCardModels(dying[i]);
                    }
                }
            }
        }
        finally
        {
            _defersSweepTriggers = alreadyDeferred;
        }
    }

    /// <summary>Removes the creatures marked to die together.</summary>
    private static void RemoveDeaths(Seat seat, List<GoldfishPlayer.Permanent>? deaths)
    {
        if (deaths is not null)
        {
            seat.Player.PutInGraveyard(deaths);
        }
    }

    /// <summary>Chooses the living opponent with the highest estimated board threat.</summary>
    internal Seat? OpponentWithHighestThreat(Seat controller)
    {
        Seat? target = null;
        int best = int.MinValue;
        int index = Array.IndexOf(Order, controller.Position);
        for (int offset = 1; offset < TableSimulator.SeatCount; offset++)
        {
            Seat seat = SeatAtOffset(index, offset);
            if (seat.Loss is not null)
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
                Eliminate(seat, TableLossCause.Poison, source.Position);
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
