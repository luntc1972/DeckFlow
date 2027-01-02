using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>A counter at the seat’s next priority window, optionally restricted to a table turn or root frame.</summary>
internal readonly record struct StackAnswer(int Seat, int CardId, int TargetId, int? Turn = null, int? RootId = null);

/// <summary>Internal scripted table adapter for the cast and life-trigger pilot. Never selected by deck data.</summary>
internal sealed partial class GoldfishStackPilot(params StackAnswer[] answers) : IGoldfishStackHost<GoldfishStackPilot.Item>
{
    internal readonly record struct Item(int CardId, int TargetId = 0, GoldfishPlayer.Permanent? Source = null,
        Effect? Effect = null, GoldfishRuleAction? Action = null, int? Caster = null, int Amount = 0,
        GoldfishCardRule? Rule = null, StationActivation? Station = null, GoldfishCard? CopyOf = null,
        TargetedSpell? Targeted = null, bool Free = false, ModelSpell? Model = null,
        GoldfishPlayer.Permanent? Subject = null, ModelAbility Ability = ModelAbility.None,
        GoldfishPlayer.LandActivationChoice? LandActivation = null,
        GoldfishPlayer.GraveyardTarget? GraveyardTarget = null, GoldfishPlayer.ChannelChoice? Channel = null,
        GoldfishSagaChapter? Chapter = null, GoldfishSearch.EntryTrigger? EntrySearch = null,
        GoldfishLoyaltyMode? Loyalty = null, PendingCopy? CopyTrigger = null,
        GoldfishPlayer.CounterSnapshot? StoredCounters = null, GoldfishPlayer.GraveyardTarget? DeathReturn = null)
    {
        // Channel and graveyard triggers lack a battlefield source. Neither moves a second card on completion.
        internal bool IsAbility => Source is not null || Effect is not null || Station is not null
            || Ability != ModelAbility.None || Channel is not null || CopyTrigger is not null;
    }

    // The trigger has no targets of its own. Its copy keeps the original spell's choices even if that spell leaves.
    internal sealed record PendingCopy(Item Spell, int Count, int? TargetedSource);

    internal sealed record ModelSpell(GoldfishCard Spell, TableRemoval.Target Target, int Counters, bool Wins, int Charge,
        int? PlayerTarget);

    private TableGame _game = null!;
    private GoldfishStack<Item> _stack = null!;
    private readonly TableGame.LifeChange[] _causes = new TableGame.LifeChange[TableSimulator.SeatCount];
    private readonly List<string> _trace = [];
    private readonly Dictionary<GoldfishPlayer.Permanent, int> _markedDamage = [];
    private readonly List<StackAnswer> _answers = [.. answers];
    private int _active;
    private int _root;
    private bool _advancing;
    private bool _useTablePolicy;

    internal void UseTablePolicy() => _useTablePolicy = _answers.Count == 0 && _targetResponses is null;

    /// <summary>Ranks a controller’s simultaneous triggers from bottom to top. Ties keep capture order.</summary>
    internal Func<StackFrame<Item>, int>? TriggerRank { get; init; }
    /// <summary>Exercises profiled decks through the existing card models and shared stack.</summary>
    internal bool UseCardModels { get; init; }
    internal bool RecordTrace { get; init; }
    internal Action<int>? BeforePriority { get; init; }
    internal int ActionLimit { get; init; } = GoldfishStack<Item>.DefaultActionLimit;
    internal int TriggerLimit { get; init; } = GoldfishTriggerQueue.Limit;
    internal int RemainingTriggers => _stack.RemainingTriggers;
    internal int UnusedAnswers => _answers.Count + (_targetResponses?.Count ?? 0);
    internal int LegacyDispatchAttempts { get; private set; }
    internal string? StopReason => _stack?.StopReason;

    internal void RejectLegacyDispatch()
    {
        LegacyDispatchAttempts++;
        throw new InvalidOperationException("The scripted stack cannot dispatch through the legacy scheduler.");
    }

    internal IReadOnlyList<string> Trace => _trace;
    internal int EntryCount { get; private set; }
    internal StackExit Exit { get; private set; }
    internal StackOutcome RootOutcome => _root == 0 && Exit == StackExit.Stopped ? StackOutcome.Stopped : Outcome(_root);
    internal int Depth => _stack.Depth;
    internal StackOutcome Outcome(int id) => _stack.Outcome(id);

    internal void Attach(TableGame game, IReadOnlyList<GoldfishDeck> decks)
    {
        if (_game is not null)
        {
            throw new InvalidOperationException("A stack pilot belongs to one table.");
        }
        if (_answers.Any(answer => (uint)answer.Seat >= game.Seats.Length || answer.Turn is <= 0 || answer.RootId is <= 0))
        {
            throw new ArgumentException("The response script contains an invalid seat, turn or root.", nameof(answers));
        }
        if (!UseCardModels)
        {
            ValidateScriptedDecks(decks);
        }
        _game = game;
        _stack = new GoldfishStack<Item>(this, game.Order, triggerLimit: TriggerLimit, actionLimit: ActionLimit);
    }

    private static void ValidateScriptedDecks(IReadOnlyList<GoldfishDeck> decks)
    {
        foreach (var deck in decks)
        {
            if (deck.Combos.Count != 0)
            {
                throw new NotSupportedException("The stack pilot cannot run combo sequences.");
            }
            GoldfishCard? previous = null;
            foreach (var card in deck.Facts.Cards)
            {
                // A run of identical library slots shares one immutable profile.
                if (ReferenceEquals(card, previous))
                {
                    continue;
                }
                previous = card;
                if (!Supports(card) || card.LoyaltyModes.Count > 0 || card.LandActivation is not null || card.LandChannel is not null || deck.CardRules.LandFetch(card) is not null)
                {
                    throw new NotSupportedException($"The stack pilot cannot schedule {card.Name}.");
                }
            }
        }
    }

    // Restrict the pilot before a turn starts. Unsupported abilities must never run on a second scheduler.
    private static bool Supports(GoldfishCard card)
    {
        if (card.Search is not null || card.LandsToHand != 0 || card.LandsToBattlefield != 0 || card.HasApproximateEffects
            || card.TapsOpposingCreatures || card.TransmuteLineIndex is not null || card.IsRitual
            || card.PermanentMana.Amount != 0 || card.AttackTransform is not null
            || card.ReturnedPlaneswalker is not null || card.CounterTransformFace is not null)
        {
            return false;
        }
        // The restricted scheduler supports a single compiled entry multiplier or scaling token rule.
        if (card is { IsCreature: true, IsPermanent: true, Types: CardType.Creature, OracleText: "", Rules.Count: 0 }
            && card.Effects is [var entryGrant]
            && entryGrant == new Effect(EffectKind.AdditionalLegendaryOrArtifactEntry, Trigger.Continuous, 1))
        {
            return true;
        }
        if (card is { IsLegendary: true, IsCreature: true, IsPermanent: true, OracleText: "", Effects.Count: 0 })
        {
            if (card.Types == CardType.Creature
                && card.Rules is [var entry] && entry.When == GoldfishRuleEvent.Enters
                && entry.Spell is null && entry.Controller is null && entry.Scope is null && entry.MinimumCharge == 0
                && entry.Actions is [var action]
                && action.Token is { } token
                && action == new GoldfishRuleAction(GoldfishOperation.CreateToken) { Token = token })
            {
                return true;
            }
        }
        if (card.PlayerHexproof != PlayerHexproofDuration.None)
        {
            // The restricted pilot accepts permanent roots only.
            return card.IsPermanent && card.PlayerHexproof == PlayerHexproofDuration.WhileControlled
                && card.Effects.Count == 0 && card.Rules.Count == 0
                && card.OracleText == GoldfishCardRules.Default.StackAbilities.StaticWard;
        }
        if (GoldfishCardRules.Default.StackAbilities.SupportsOpponentTrigger(card)
            || SupportsEventRules(card) || SupportsTargeted(card) || SupportsDrawLoss(card))
        {
            return true;
        }
        if (card.IsCreature && card.IsPermanent)
        {
            if (card.Rules.Count != 0)
            {
                return false;
            }
            return card.Types == CardType.Creature && (GoldfishCardRules.Default.StackAbilities.SupportsCombatAbility(card)
                || (card.OracleText.Length == 0 && card.Effects.All(SupportedTrigger)));
        }
        if (card.Effects.Count != 0 || card.Rules.Count != 0)
        {
            return false;
        }
        return card is { IsBasicLand: true, IsLand: true, LandMana: { Colors: ManaColor.Blue, Amount: 1 } }
            || card is { Name: "Blank", CastingCost.IsPayable: false }
            || IsCounter(card) || SupportsCopySpell(card);
    }

    private static bool SupportedTrigger(Effect effect) =>
        effect.Trigger is Trigger.OpponentCastsSpell or Trigger.LifeGained or Trigger.OpponentLifeLost
        && effect.Kind is EffectKind.LifeGain or EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss
        && (effect.Kind != EffectKind.TargetOpponentLifeLoss || effect.Trigger == Trigger.OpponentCastsSpell)
        && effect == new Effect(effect.Kind, effect.Trigger, effect.Amount) { DrainLifeGain = effect.DrainLifeGain };

    // A paid counter with only a targeting clause needs no rider or alternate-cost handler.
    private bool CanCounter(GoldfishCard card) => IsCounter(card)
        || UseCardModels && TableCounterspell.Response(card) is not null
        || UseCardModels && card.Types.HasFlag(CardType.Instant) && TableCounterspell.IsSupported(card)
            && card.OracleText.StartsWith("Counter target ", StringComparison.OrdinalIgnoreCase)
            && !card.OracleText.Contains(" unless ", StringComparison.OrdinalIgnoreCase)
            && card.OracleText.AsSpan().TrimEnd('.').IndexOfAny('.', '\n') < 0;

    private static bool IsCounter(GoldfishCard card) =>
        card is
        {
            Types: CardType.Instant, OracleText: "Counter target spell.",
            CastingCost: { Generic: 0, Life: 0, Symbols: [{ Colors: ManaColor.Blue, GenericAlternative: 0 }] }
        }
        && TableCounterspell.IsCounter(card);

    internal void BeginTurn(int position)
    {
        ResetPaymentPlans();
        _active = position;
        _precombatAttempts?.Clear();
        _lastStep = TurnStep.Upkeep;
        _stack.BeginTurn(position);
    }

    internal bool Cast(TableGame.Seat seat, int id, Cost? payment = null, int tax = 0, Cost? reserve = null)
    {
        bool fromCommandZone = payment is not null && seat.Player.IsCommander(id) && !seat.Player.CommanderInPlay[id];
        if (_advancing || seat.Position != _active || !seat.MainPhase || (!fromCommandZone && !seat.Player.Hand.Contains(id))
            || !seat.Player.Card(id).IsPermanent)
        {
            throw new InvalidOperationException("Only the active main-phase pilot may advance a root cast.");
        }

        if (seat.Player.CannotCastSpells)
        {
            return false;
        }
        if (payment is not null && !seat.Player.Mana.Pay(payment, tax, spend: false, reserve: reserve,
            effectLife: GoldfishPolicy.LifeLoss(seat.Player, id)))
        {
            return false;
        }
        return AdvanceRoot(() => Commit(seat, id, 0, payment, tax, reserve));
    }

    private bool AdvanceRoot(Func<int> commit)
    {
        _advancing = true;
        try
        {
            _root = commit();
            Exit = _stack.AdvanceToEmptyStackDecision(_root);
            if (Exit == StackExit.ActiveDeparted)
            {
                // The surviving seats already passed on an empty stack during this main phase.
                _lastStep = _lastStep < TurnStep.EndOfCombat ? TurnStep.PrecombatMain : TurnStep.PostcombatMain;
            }
            if (RecordTrace)
            {
                _trace.Add(StopReason is null ? $"Exit {Exit}" : $"Exit {Exit} ({StopReason})");
            }
            if (Exit == StackExit.Stopped)
            {
                _game.StopStackPilot();
            }
            return RootOutcome == StackOutcome.Resolved && _game.Seats[_active].Loss is null && Exit != StackExit.Stopped;
        }
        finally
        {
            _advancing = false;
        }
    }

    private int Commit(TableGame.Seat seat, int cardId, int targetId, Cost? payment = null, int tax = 0, Cost? reserve = null,
        GoldfishPlayer.Permanent? sacrifice = null)
    {
        int id = _stack.Commit(seat.Position, new Item(cardId, targetId, Free: payment is null));
        if (id == 0)
        {
            return 0;
        }
        // Payment is preflighted, then committed once after the scheduler accepts the frame.
        if (payment is not null && !seat.Player.Mana.Pay(payment, tax, reserve: reserve,
            effectLife: GoldfishPolicy.LifeLoss(seat.Player, cardId)))
        {
            throw new InvalidOperationException("A preflighted spell payment became unavailable.");
        }
        if (sacrifice is not null)
        {
            seat.Player.RemoveCreatures([sacrifice]);
        }
        if (targetId != 0)
        {
            if (CanCounter(seat.Player.Card(cardId)))
            {
                seat.CounterspellsUsed++;
            }
        }
        if (RecordTrace && _stack.TryGet(id, out var frame))
        {
            _trace.Add($"Commit {id} parent={frame.CauseId} seat={seat.Position} card={cardId} target={targetId}");
        }
        seat.Player.TakeFromOrigin(cardId, free: payment is null);
        return id;
    }

    bool IGoldfishStackHost<Item>.Respond(int seat)
    {
        BeforePriority?.Invoke(seat);
        if (!_stack.Stopped && TryRespondWithTarget(seat, out bool committed))
        {
            return committed;
        }
        if (UseCardModels && !_stack.Stopped && TryTapToCopy(_game.Seats[seat]))
        {
            return true;
        }
        if (UseCardModels && !_stack.Stopped && TryShootBeforeHexproof(_game.Seats[seat]))
        {
            return true;
        }
        if (UseCardModels && !_stack.Stopped && _game.Seats[seat].Player.HasLandSagas
            && _stack.TryGet(_stack.TopId, out var chapter) && chapter.Controller == seat
            && chapter.Payload.Chapter is not null
            && _game.Seats[seat].Player.RespondBeforeSagaExpires(chapter.Payload.Source!, this))
        {
            return true;
        }
        if (_useTablePolicy && !_stack.Stopped)
        {
            var responder = _game.Seats[seat];
            return TryCounterThreat(responder) || TryProtectCore(responder)
                || TryRemoveAttackCommander(responder) || TryAnswerAttack(responder)
                || TryDefendCombat(responder)
                || TryFlashResponse(responder);
        }
        // A rejected proposal leaves this seat with priority. A budget stop leaves the script untouched.
        int index = 0;
        while (!_stack.Stopped && index < _answers.Count)
        {
            var next = _answers[index];
            if (_game.Seats[next.Seat].Loss is not null)
            {
                RejectAnswer(index, "seat departed");
            }
            else if (next.Turn < _game.Turn || next.RootId < _root)
            {
                RejectAnswer(index, "priority window passed");
            }
            // Keep a future cast's answer queued while looking for a live draw or combat response.
            else if (_root == 0 && (next.Turn > _game.Turn || next.RootId is not null || !_stack.TryGet(next.TargetId, out _)))
            {
                index++;
            }
            else if (next.Seat != seat || next.Turn > _game.Turn || next.RootId > _root)
            {
                return false;
            }
            else if (TryAnswer(_game.Seats[seat], index))
            {
                return true;
            }
        }
        return false;
    }

    internal bool HasPlayerHexproof(int position) => _game.Seats[position].Player.HasPlayerHexproof;

    // Respond one activation at a time. The protection spell stays underneath each shot
    // and all players get priority again before the next object resolves.
    private bool TryTapToCopy(TableGame.Seat seat)
    {
        var player = seat.Player;
        if (!player.HasCopyActivations || player.Driver.Finished)
        {
            return false;
        }
        for (int i = _stack.Depth - 1; i >= 0; i--)
        {
            var frame = _stack.FrameAt(i);
            if (frame.Controller != seat.Position || frame.Payload.IsAbility || frame.Payload.CopyOf is not null)
            {
                continue;
            }
            var spell = Spell(frame);
            if (!spell.IsInstantOrSorcerySpell)
            {
                continue;
            }
            foreach (var source in player.Board)
            {
                if (!player.CanTapToCopy(source))
                {
                    continue;
                }
                var copy = new PendingCopy(frame.Payload with { CopyOf = spell }, 1,
                    spell.Storm is { ChooseNewTargets: true } ? frame.Id : null);
                int id = _stack.Commit(seat.Position, new Item(source.Id, TargetId: frame.Id, Source: source, CopyTrigger: copy));
                if (id == 0)
                {
                    return false;
                }
                player.Tap(source);
                return true;
            }
        }
        return false;
    }

    private bool TryShootBeforeHexproof(TableGame.Seat seat)
    {
        if (!seat.Player.HasCounterDamage || !_stack.TryGet(_stack.TopId, out var pending)
            || pending.Controller == seat.Position || pending.Payload.Model is not { } model)
        {
            return false;
        }
        var target = _game.Seats[pending.Controller];
        GoldfishPlayer.Permanent? creature = null;
        GoldfishPlayer.Permanent? outlet = null;
        if ((model.Spell.PlayerHexproof != PlayerHexproofDuration.None || model.Spell.SpellResponse is { Gift: true })
            && _game.CanRespondWithCounters(seat, target))
        {
            outlet = FindShooter(seat, target, Math.Ceiling(target.Life), null);
        }
        if (outlet is null && TableProtection.ProtectsPermanents(model.Spell)
            && _stack.TryGet(pending.CauseId, out var threat) && _game.CanEvaluateCounterDamage(seat))
        {
            (creature, outlet) = ChooseCoreShot(seat, target, threat);
        }

        if (outlet is null)
        {
            return false;
        }

        int id = _stack.Commit(seat.Position, new Item(outlet.Id, Source: outlet,
            Caster: target.Position, Subject: creature, Ability: ModelAbility.CounterShot));
        if (id == 0)
        {
            return false;
        }
        outlet.PowerCounters--;
        outlet.Power--;
        if (TableGame.OutletToughness(outlet) <= 0)
        {
            seat.Player.RemoveCreatures([outlet]);
        }
        if (RecordTrace)
        {
            _trace.Add($"Counter shot {id} seat={seat.Position} target={target.Position}");
        }
        return true;
    }

    // Only allocate the target-selection callback when a protection response is actually pending.
    private (GoldfishPlayer.Permanent? Creature, GoldfishPlayer.Permanent? Outlet) ChooseCoreShot(
        TableGame.Seat seat, TableGame.Seat target, StackFrame<Item> threat)
    {
        GoldfishPlayer.Permanent? outlet = null;
        var creature = ThreatenedCore(target, threat, victim =>
        {
            if (!victim.Creature || !TableCombat.HasLethalDamage(target.Player, victim, int.MaxValue))
            {
                return false;
            }
            int needed = GoldfishEffects.Toughness(target.Player, victim) - _markedDamage.GetValueOrDefault(victim);
            outlet = FindShooter(seat, target, needed, victim);
            return outlet is not null;
        });
        return (creature, outlet);
    }

    private GoldfishPlayer.Permanent? FindShooter(TableGame.Seat seat, TableGame.Seat target,
        double needed, GoldfishPlayer.Permanent? victim)
    {
        foreach (var piece in seat.Player.Board)
        {
            if (!piece.Removed && piece.Creature && piece.PowerCounters >= needed && needed > 0
                && TableGame.IsCounterDamageSource(piece.Card) && TableGame.OutletToughness(piece) >= needed
                && (victim is null || CanShootCreature(seat, target, victim, piece)))
            {
                return piece;
            }
        }
        return null;
    }

    private bool TryFlashResponse(TableGame.Seat seat) =>
        UseCardModels && _stack.TryGet(_stack.TopId, out var pending) && pending.Controller != seat.Position
        && !pending.Payload.IsAbility && pending.Payload.CopyOf is null && seat.Player.TryFlashPermanent();

    private bool TryAnswerAttack(TableGame.Seat seat)
    {
        if (!UseCardModels || _stack.Depth != 0)
        {
            return false;
        }
        int id = _game.DefenseCard(seat);
        return id >= 0 && Commit(seat, id, 0, seat.Player.CostToPay(id, out int tax), tax) != 0;
    }

    private bool TryCounterThreat(TableGame.Seat seat)
    {
        if (!_stack.TryGet(_stack.TopId, out var target) || target.Controller == seat.Position
            || target.Payload.IsAbility)
        {
            return false;
        }
        var spell = Spell(target);
        var caster = _game.Seats[target.Controller];
        bool protectsCore = false;
        if (target.Payload.Targeted is { } removal)
        {
            foreach (var aim in removal.Chosen)
            {
                if (aim.Controller == seat && aim.Permanent is { } permanent && TableGame.IsCorePermanent(seat, permanent))
                {
                    protectsCore = true;
                    break;
                }
            }
        }
        protectsCore |= target.Payload.Model?.Target is { Controller: { } owner, Permanent: { } piece }
            && owner == seat && TableGame.IsCorePermanent(seat, piece);
        // Overload threatens our nonlands without selecting a target or changing the spell's mana value.
        bool protectsBoard = false;
        if (target.Payload.Model?.Target.Removal.Kind == TableRemoval.Kind.OpponentsBounce)
        {
            foreach (var permanent in seat.Player.Board)
            {
                if (!permanent.Land && TableGame.IsCorePermanent(seat, permanent))
                {
                    protectsBoard = true;
                    break;
                }
            }
        }
        bool defendingSpell = false;
        bool wouldCounterOwnSpell = false;
        if (target.Payload.TargetId != 0 && _stack.TryGet(target.Payload.TargetId, out var defended)
            && defended.Controller == seat.Position && CanCounter(spell))
        {
            defendingSpell = true;
            wouldCounterOwnSpell = !CannotCounter(defended);
        }
        bool protectedSpell = CannotCounter(target);
        if (target.Payload.Model?.Wins != true && !protectsCore && !protectsBoard && !defendingSpell
            && (!TableGame.IsCounterThreat(spell) || _game.OpponentWithHighestThreat(seat) != caster))
        {
            return false;
        }

        var player = seat.Player;
        foreach (int id in player.HandWithFreeAnswersFirst())
        {
            var card = player.Card(id);
            if (!CanCounter(card) || !player.MayCast(id) || !CanAnswerSpell(card, target)
                || protectedSpell && TableCounterspell.Response(card)?.ReturnToHand != true
                || wouldCounterOwnSpell && TableCounterspell.Response(card)?.AllOthers == true)
            {
                continue;
            }
            if (TableGame.PrepareCounterPayment(player, id, out var payment, out int tax, out var sacrifice))
            {
                bool committed = Commit(seat, id, target.Id, payment, tax, sacrifice: sacrifice) != 0;
                if (committed && protectsCore && spell.TableInteraction.Kind == TableRemoval.Kind.Targeted)
                {
                    seat.CoreRemovalCounterspellsUsed++;
                }
                return committed;
            }
        }
        return false;
    }

    private bool TryAnswer(TableGame.Seat seat, int index)
    {
        var answer = _answers[index];
        var player = seat.Player;
        int id = answer.CardId;
        if (!_stack.TryGet(answer.TargetId, out var target) || target.Payload.IsAbility)
        {
            return RejectAnswer(index, "no target spell");
        }
        if (!player.Hand.Contains(id) || !player.MayCast(id) || !CanAnswerSpell(player.Card(id), target))
        {
            return RejectAnswer(index, "illegal answer");
        }
        if (!TableGame.PrepareCounterPayment(player, id, out var payment, out int tax, out var sacrifice))
        {
            return RejectAnswer(index, "cannot pay");
        }

        if (Commit(seat, id, answer.TargetId, payment, tax, sacrifice: sacrifice) == 0)
        {
            return false;
        }
        _answers.RemoveAt(index);
        return true;
    }

    private bool RejectAnswer(int index, string reason)
    {
        var answer = _answers[index];
        _answers.RemoveAt(index);
        if (RecordTrace)
        {
            _trace.Add($"Reject seat={answer.Seat} card={answer.CardId} target={answer.TargetId} {reason}");
        }
        return false;
    }

    private bool CannotCounter(StackFrame<Item> frame) =>
        TableCounterspell.CannotBeCountered(Spell(frame)) || _game.Seats[frame.Controller].Player.SpellsUncounterable();

    private GoldfishCard Spell(StackFrame<Item> frame) =>
        frame.Payload.CopyOf ?? frame.Payload.Model?.Spell ?? _game.Seats[frame.Controller].Player.Card(frame.Payload.CardId);

    internal void CaptureEffect(GoldfishPlayer owner, GoldfishPlayer.Permanent source, int index,
        GoldfishPlayer.Permanent? subject, int amount, int? caster)
    {
        if (index < 0)
        {
            CaptureAbility(owner, source, source.Card.Rules[~index]);
            return;
        }
        if (!UseCardModels && (subject is not null || !SupportedTrigger(source.Card.Effects[index]) && !SupportsDrawLoss(source.Card)))
        {
            throw new NotSupportedException("Unexpected trigger in the stack pilot.");
        }
        Capture(owner, new Item(source.Id, Source: source, Effect: source.Card.Effects[index], Caster: caster, Amount: amount, Subject: subject));
    }

    internal void ReserveDrawCosts(GoldfishPlayer payer, ref GoldfishPlayer.DrawCosts costs)
    {
        for (int i = 0; i < _stack.Depth; i++)
        {
            var frame = _stack.FrameAt(i);
            var controller = _game.Seats[frame.Controller].Player;
            var item = frame.Payload;
            if (item.Effect is { } effect)
            {
                costs.AddPending(payer, controller, effect, item.Caster, item.Source);
            }
            else if (controller != payer && payer.Driver is TableGame.Seat seat && item.Caster == seat.Position
                && item.Action is { Action: GoldfishOperation.DrainCaster, Choice: not "decline" } drain)
            {
                costs.Life += drain.Count;
            }
            else if (controller == payer && item.Model is { Target.IsModal: false, Target.IsLegal: true } model)
            {
                costs.AddResolution(model.Spell);
            }
        }
    }

    internal bool CaptureNextSpellCopy(GoldfishPlayer owner, int cardId, GoldfishCard spell, int count)
    {
        int seat = ((TableGame.Seat)owner.Driver).Position;
        for (int i = _stack.Depth - 1; i >= 0; i--)
        {
            var frame = _stack.FrameAt(i);
            if (frame.Controller == seat && frame.Payload.CardId == cardId && !frame.Payload.IsAbility && frame.Payload.CopyOf is null)
            {
                var announced = spell.VariableSearch is null ? spell : frame.Payload.Model!.Spell;
                var copy = new PendingCopy(frame.Payload with { CopyOf = announced }, count,
                    spell.Storm is { ChooseNewTargets: true } ? frame.Id : null);
                return Capture(owner, new Item(cardId, CopyTrigger: copy));
            }
        }
        throw new InvalidOperationException("A cast-triggered copy requires the announced spell on the stack.");
    }

    internal void CaptureGraveyardShuffle(GoldfishPlayer owner, int cardId, Effect effect) =>
        Capture(owner, new Item(cardId, Effect: effect));

    internal void CaptureRule(GoldfishPlayer owner, GoldfishPlayer.Permanent source, GoldfishRuleAction action, GoldfishPlayer caster) =>
        Capture(owner, new Item(source.Id, Source: source, Action: action, Caster: ((TableGame.Seat)caster.Driver).Position));

    internal bool CaptureChapter(GoldfishPlayer owner, GoldfishPlayer.Permanent source, GoldfishSagaChapter chapter) =>
        Capture(owner, new Item(source.Id, Source: source, Chapter: chapter));

    internal void CaptureDeathReturn(GoldfishPlayer owner, GoldfishPlayer.Permanent source, GoldfishPlayer.GraveyardTarget target) =>
        Capture(owner, new Item(source.Id, Source: source, DeathReturn: target));

    internal void CaptureEntrySearch(GoldfishPlayer owner, GoldfishPlayer.Permanent source, GoldfishSearch.EntryTrigger search) =>
        Capture(owner, new Item(source.Id, Source: source, EntrySearch: search));

    internal void CaptureTransformation(GoldfishPlayer owner, GoldfishPlayer.Permanent source, ModelAbility ability) =>
        Capture(owner, new Item(source.Id, Source: source, Ability: ability));

    internal void CaptureCombatExile(GoldfishPlayer owner, GoldfishPlayer.Permanent token) =>
        Capture(owner, new Item(token.Id, Source: token, Ability: ModelAbility.CombatExile));

    private bool Capture(GoldfishPlayer owner, Item item)
    {
        RequireActiveAction();
        int seat = ((TableGame.Seat)owner.Driver).Position;
        var frame = _stack.Capture(seat, item);
        if (RecordTrace && frame.Id != 0)
        {
            _trace.Add($"Trigger {frame.Id} parent={frame.CauseId} seat={seat} source={item.CardId} caster={item.Caster}");
        }
        return frame.Id != 0;
    }

    // Place later chapters below earlier ones when one event crosses several thresholds.
    int IGoldfishStackHost<Item>.PlacementOrder(StackFrame<Item> frame) =>
        TriggerRank?.Invoke(frame) ?? (frame.Payload.Chapter is { } chapter ? -chapter.Number : frame.Id);

    internal GoldfishPlayer.Permanent? ThreatenedAlly(TableGame.Seat seat, GoldfishPlayer.Permanent source) =>
        _stack.TryGet(_stack.TopId, out var threat)
            ? ThreatenedCore(seat, threat, target => target != source && seat.Player.CanPhaseAlly(source, target)) : null;

    bool IGoldfishStackHost<Item>.PrepareTrigger(StackFrame<Item> frame, out Item payload)
    {
        payload = frame.Payload;
        if (payload.Effect is { OptionalTarget: not TableRemoval.Victims.None } optional)
        {
            payload = payload with { Subject = _game.Seats[frame.Controller].Player.ChoosePermanentTarget(optional) };
            return true;
        }
        if (payload.Effect is { Kind: EffectKind.ChooseLifeModes } modes)
        {
            payload = payload with { Amount = _game.Seats[frame.Controller].Player.ChooseLifeModes(modes) };
            return true;
        }
        if (payload.Chapter?.Action == GoldfishChapterAction.CopyToken)
        {
            payload = payload with { Subject = _game.Seats[frame.Controller].Player.ChooseChapterToken(payload.Source!) };
            return payload.Subject is not null;
        }
        if (payload is { Source: { } grantSource, Effect: { } grant } && GoldfishPlayer.NeedsCounterRecipient(grant))
        {
            var recipient = _game.Seats[frame.Controller].Player.CounterRecipient(grantSource, grant);
            payload = payload with { Subject = recipient };
            return recipient is not null;
        }
        if (payload.Effect is { Kind: EffectKind.AddExistingCounter } && payload.Source is { } counterSource)
        {
            payload = payload with { Subject = _game.Seats[frame.Controller].Player.ChooseCounterPermanent(counterSource) };
            return payload.Subject is not null;
        }
        if (payload.Effect is { Kind: EffectKind.PhaseOutWithAlly } phase && payload.Source is { } ship)
        {
            payload = payload with { Subject = _game.Seats[frame.Controller].Player.ChoosePhaseAlly(ship, phase) };
            return true;
        }
        if (payload.Effect?.Kind == EffectKind.DamageAnyTarget)
        {
            int? targetSeat = _game.Seats[frame.Controller].Player.Driver.ChooseDamageTarget();
            payload = payload with { Caster = targetSeat };
            return targetSeat.HasValue;
        }
        if (payload.Action?.Action == GoldfishOperation.DamageOpponent
            || payload.Effect is { Kind: EffectKind.TargetOpponentLifeLoss, Trigger: Trigger.CardDrawn or Trigger.LifeGained })
        {
            int? targetSeat = _game.OpponentWithHighestThreat(_game.Seats[frame.Controller], requireTargetable: true)?.Position;
            payload = payload with { Caster = targetSeat };
            return targetSeat.HasValue;
        }
        if (payload is { Effect.Evasion.OptionalAlly: true, Source: { } source })
        {
            payload = payload with { Subject = _game.Seats[frame.Controller].Player.PickEvasionTarget(source) };
            return true;
        }
        if (payload.Effect?.Kind == EffectKind.ReturnCreatureCard)
        {
            payload = payload with { GraveyardTarget = _game.Seats[frame.Controller].Player.ChooseReanimationTarget() };
            return payload.GraveyardTarget is not null;
        }
        if (payload.Effect?.Kind == EffectKind.BlinkOtherPermanent)
        {
            payload = payload with { Subject = _game.Seats[frame.Controller].Player.ChooseBlinkTarget(payload.Source!) };
            return true;
        }
        if (payload.Effect is { Kind: EffectKind.GraveyardToBattlefield } recovery)
        {
            var graveyard = _game.Seats[frame.Controller].Player.ChooseRecoveryTarget(recovery);
            payload = payload with { GraveyardTarget = graveyard };
            return graveyard is not null;
        }
        if (payload.Rule?.Actions is not [{ Action: GoldfishOperation.GraveyardToTop } action])
        {
            return true;
        }

        var target = _game.Seats[frame.Controller].Player.ChooseGraveyardTarget(action);
        if (target is null)
        {
            return false;
        }
        payload = payload with { GraveyardTarget = target };
        return true;
    }

    StackOutcome IGoldfishStackHost<Item>.Resolve(StackFrame<Item> frame)
    {
        var player = _game.Seats[frame.Controller].Player;
        var item = frame.Payload;
        if (item.CopyTrigger is { } pending)
        {
            // Targeted activations require the original spell. Cast triggers retain the snapshot independently.
            if (item.TargetId != 0 && (!_stack.TryGet(item.TargetId, out var originalFrame)
                || originalFrame.Controller != frame.Controller || originalFrame.Payload.IsAbility))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            int[]? targets = null;
            if (pending.TargetedSource is int original && pending.Spell.Model is { PlayerTarget: int chosenPlayer } model)
            {
                targets = player.ChooseStormTargets(model.Spell, chosenPlayer, pending.Count, _stack.TryGet(original, out _));
            }
            for (int i = 0; i < pending.Count; i++)
            {
                var spellCopy = pending.Spell;
                if (targets is not null)
                {
                    spellCopy = spellCopy with { Model = spellCopy.Model! with { PlayerTarget = targets[i] } };
                }
                if (_stack.Commit(frame.Controller, spellCopy) == 0)
                {
                    return StackOutcome.Stopped;
                }
            }
            for (int i = 0; i < pending.Count && !player.Driver.Finished; i++)
            {
                player.TriggerMagecraft();
            }
            return StackOutcome.Resolved;
        }
        if (item.DeathReturn is { } death)
        {
            player.ReturnTapped(death);
            return StackOutcome.Resolved;
        }
        if (item.EntrySearch is { } search)
        {
            search.Resolve(player);
            return StackOutcome.Resolved;
        }
        if (item.Chapter is { } chapter)
        {
            if (chapter.Action == GoldfishChapterAction.CopyToken
                && (item.Subject is null || !player.CanCopyToken(item.Source!, item.Subject)))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            player.ResolveChapter(item.Source!, chapter, item.Subject);
            return StackOutcome.Resolved;
        }
        if (item.Ability == ModelAbility.CounterShot)
        {
            int target = item.Caster!.Value;
            if (item.Subject is { } victim)
            {
                return ResolveCreatureShot(_game.Seats[frame.Controller], _game.Seats[target], victim, item.Source!);
            }
            if (!_game.CanShootPlayer(_game.Seats[target]))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            _game.ResolveCounterDamage(frame.Controller, target);
            return StackOutcome.Resolved;
        }
        if (item.Loyalty is { } loyalty)
        {
            return player.ResolveLoyalty(item.Source!, loyalty, item.Subject, item.Caster)
                ? StackOutcome.Resolved : StackOutcome.AllTargetsIllegal;
        }
        if (item.Channel is { } channel)
        {
            return player.ResolveChannel(channel) ? StackOutcome.Resolved : StackOutcome.AllTargetsIllegal;
        }
        if (item.LandActivation is { } landChoice)
        {
            return player.ResolveLandActivation(landChoice) ? StackOutcome.Resolved : StackOutcome.AllTargetsIllegal;
        }
        if (item.Ability is ModelAbility.AttackTransform or ModelAbility.TransformBonus or ModelAbility.UpkeepTransform)
        {
            player.ResolveTransformation(item.Source!, item.Ability);
            return StackOutcome.Resolved;
        }
        if (item.Ability == ModelAbility.CombatExile)
        {
            if (item.Source is { Removed: false } token && player.Board.Contains(token))
            {
                player.RemoveFromBoard(token);
            }
            return StackOutcome.Resolved;
        }
        if (item.Ability == ModelAbility.ReturnEnchantedCard)
        {
            player.ReturnEnchantedCard(item.Source!);
            return StackOutcome.Resolved;
        }
        if (item.Ability == ModelAbility.SacrificeEnchantedCreature)
        {
            player.SacrificeEnchantedCreature(item.Subject!);
            return StackOutcome.Resolved;
        }
        if (item.Ability is ModelAbility.Equip or ModelAbility.EquipPlaneswalker)
        {
            return player.ResolveEquip(item.Source!, item.Subject!, item.Ability == ModelAbility.EquipPlaneswalker)
                ? StackOutcome.Resolved : StackOutcome.AllTargetsIllegal;
        }
        if (item.StoredCounters is { } stored)
        {
            player.PlaceCounters(item.Source!, stored);
            return StackOutcome.Resolved;
        }
        if (item.Ability == ModelAbility.GainLevel)
        {
            player.ResolveLevel(item.Source!, item.Amount);
            return StackOutcome.Resolved;
        }
        if (item.Ability == ModelAbility.LandFetch)
        {
            player.ResolveLandFetch(item.Source!);
            return StackOutcome.Resolved;
        }
        if (item.Ability == ModelAbility.BoardCombo)
        {
            return StackOutcome.Resolved;
        }
        if (item.Targeted is not null)
        {
            return ResolveTargeted(frame);
        }
        if (item.Station is { } activation)
        {
            return ResolveStation(_game.Seats[frame.Controller], activation);
        }
        if (item.Rule is { } rule)
        {
            if (rule.AttackEntry)
            {
                _game.ResolveAttackEntry(player, rule);
                return StackOutcome.Resolved;
            }
            if (item.GraveyardTarget is { } graveyardTarget)
            {
                return player.ResolveGraveyardToTop(rule.Actions[0], graveyardTarget)
                    ? StackOutcome.Resolved : StackOutcome.AllTargetsIllegal;
            }
            ResolveAbility(player, item.Source!, rule);
        }
        else if (item.Effect is { } effect)
        {
            if (GoldfishPlayer.NeedsCounterRecipient(effect)
                && (item.Subject is null || !player.LegalCounterRecipient(item.Source!, item.Subject, effect))
                || effect.Kind == EffectKind.AddExistingCounter
                && (item.Subject is null || !player.LegalCounterPermanent(item.Source!, item.Subject)))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            if (effect.Kind == EffectKind.DamageAnyTarget && (item.Caster is not int chosen
                || !_game.CanTargetPlayer(_game.Seats[frame.Controller], _game.Seats[chosen])))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            if (effect is { Kind: EffectKind.TargetOpponentLifeLoss, Trigger: Trigger.CardDrawn or Trigger.LifeGained }
                && (item.Caster is not int opponent || !_game.CanShootPlayer(_game.Seats[opponent])))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            if (effect.Kind == EffectKind.ReturnCreatureCard)
            {
                return item.GraveyardTarget is { } creature && player.ReturnCreatureCard(creature)
                    ? StackOutcome.Resolved : StackOutcome.AllTargetsIllegal;
            }
            if (effect.Kind == EffectKind.BlinkOtherPermanent && item.Subject is { } blink
                && !player.LegalBlinkTarget(item.Source!, blink))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            if (effect.Kind is EffectKind.GraveyardToHand or EffectKind.GraveyardToBattlefield)
            {
                return item.GraveyardTarget is { } recovery && player.ResolveRecovery(effect, recovery)
                    ? StackOutcome.Resolved : StackOutcome.AllTargetsIllegal;
            }
            if (effect.OptionalTarget != TableRemoval.Victims.None && item.Subject is { } victim
                && player.LegalPermanentTarget(effect, victim) is null)
            {
                return StackOutcome.AllTargetsIllegal;
            }
            if (effect.Kind == EffectKind.PhaseOutWithAlly && item.Subject is { } phaseTarget && !player.CanPhaseAlly(item.Source!, phaseTarget))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            if (effect.Evasion is not null && item.Subject is { } ally && !player.CanTargetForEvasion(item.Source!, ally))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            GoldfishEffects.ApplyEffect(player, effect, item.Source, item.Amount, item.Caster, item.Subject);
        }
        else if (item.Action is { } action)
        {
            var caster = _game.Seats[item.Caster!.Value].Player;
            if (action.Action == GoldfishOperation.DamageOpponent)
            {
                int position = item.Caster!.Value;
                if (!_game.CanShootPlayer(_game.Seats[position]))
                {
                    return StackOutcome.AllTargetsIllegal;
                }
                player.Driver.DealDamageAndGainLife(position, action.Count, 0);
            }
            else if (action.Action == GoldfishOperation.DrawUnlessPaid)
            {
                ResolvePayment(player, item.Source!, action, caster);
            }
            else
            {
                player.ResolveRuleAction(item.Source!, action, 1, caster);
            }
        }
        else if (item.TargetId != 0 && SupportsCopySpell(Spell(frame)))
        {
            return ResolveCopySpell(frame);
        }
        else if (item.TargetId != 0 && TableCounterspell.Response(Spell(frame)) is { AllOthers: true })
        {
            // The proposed threat was only a policy hint. This mode has no targets.
            for (int index = _stack.Depth - 1; index >= 0; index--)
            {
                var other = _stack.FrameAt(index);
                if (!other.Payload.IsAbility && !CannotCounter(other))
                {
                    _stack.Counter(other.Id);
                }
            }
        }
        else if (item.TargetId != 0)
        {
            if (!_stack.TryGet(item.TargetId, out var target) || target.Payload.IsAbility
                || !TableCounterspell.Matches(Spell(frame), Spell(target)))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            bool returns = TableCounterspell.Response(Spell(frame))?.ReturnToHand == true;
            if (returns || !CannotCounter(target))
            {
                _stack.RemoveSpell(target.Id, returns);
            }
            TableGame.ApplyCounterRider(_game.Seats[target.Controller], player, Spell(frame), Spell(target));
        }
        else
        {
            if (item.Model is { } casting && !player.LegalReanimationTarget(casting.Spell, item.GraveyardTarget))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            bool removalMode = item.Model?.Target.IsModal == true;
            if (!removalMode && (item.CopyOf ?? item.Model?.Spell) is { SpellMode: not null } mode
                && !player.LegalSpellTarget(mode, item.Subject))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            if (item.Model is { } announced && !player.LegalPlayerTarget(announced.Spell, announced.PlayerTarget))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            if (item.Model is { Target.IsLegal: false })
            {
                return StackOutcome.AllTargetsIllegal;
            }
            item.Model?.Target.Resolve();
            if (item.CopyOf is { } copy)
            {
                if (!removalMode)
                {
                    player.ResolveModeledCopy(item.CardId, copy, item.Subject, item.Amount, item.GraveyardTarget,
                        item.Model?.PlayerTarget);
                }
                return StackOutcome.Resolved;
            }
            player.Resolve(item.CardId, free: item.Free, charge: item.Model?.Charge ?? 0,
                powerCounters: item.Model?.Counters ?? 0, modeTarget: item.Subject, sweepX: item.Amount,
                reanimation: item.GraveyardTarget, playerTarget: item.Model?.PlayerTarget, removalMode: removalMode,
                announced: item.Model?.Spell);
            if (!player.Card(item.CardId).IsPermanent)
            {
                return StackOutcome.Resolved;
            }
            EntryCount++;
            if (RecordTrace)
            {
                _trace.Add($"Enter {frame.Id}");
            }
        }
        return StackOutcome.Resolved;
    }

    void IGoldfishStackHost<Item>.Completed(StackFrame<Item> frame, StackOutcome outcome)
    {
        if (RecordTrace)
        {
            _trace.Add($"Complete {frame.Id} {outcome}");
        }
        if (frame.Payload.Chapter is not null)
        {
            // Countering or removing a chapter finishes its pending lifetime too.
            frame.Payload.Source!.Saga!.Complete(frame.Payload.Chapter);
        }
        if (frame.Payload.IsAbility || frame.Payload.CopyOf is not null
            || outcome is StackOutcome.RemovedWithPlayer or StackOutcome.Stopped or StackOutcome.GameEnded)
        {
            return;
        }
        var seat = _game.Seats[frame.Controller];
        if (outcome == StackOutcome.ReturnedToHand)
        {
            TableGame.FinishAnsweredSpell(seat.Player, frame.Payload.CardId, returnToHand: true);
        }
        else if (outcome == StackOutcome.Countered)
        {
            seat.SpellsCountered++;
            TableGame.FinishAnsweredSpell(seat.Player, frame.Payload.CardId);
        }
        else if (frame.Payload.TargetId != 0 || frame.Payload.Targeted is not null
            || outcome == StackOutcome.AllTargetsIllegal && frame.Payload.Model is not null)
        {
            if (!seat.Player.ExileOnStackExit(frame.Payload.CardId))
            {
                seat.Player.RecordGraveyardCard(frame.Payload.CardId);
            }
        }
    }

    internal enum TurnStep
    {
        Upkeep,
        Draw,
        PrecombatMain,
        BeginningOfCombat,
        DeclareAttackers,
        DeclareBlockers,
        FirstStrikeDamage,
        CombatDamage,
        EndOfCombat,
        PostcombatMain,
        EndStep,
        Cleanup,
    }

    private TurnStep _lastStep;

    internal TurnStep? CurrentStep { get; private set; }

    /// <summary>Returns control to the active policy when a response resolves on an empty main-phase stack.</summary>
    internal bool PassMainPhase(bool afterCombat)
    {
        // Settle the active player's own effects first. Only an actual response to passing
        // should reopen the main policy and let it select another activation.
        if (UseCardModels)
        {
            FinishModelAction();
            if (_game.Finished || _game.Seats[_active].Loss is not null)
            {
                return false;
            }
        }
        AdvanceTurnAction(static () => { }, afterCombat ? TurnStep.PostcombatMain : TurnStep.PrecombatMain);
        return Exit == StackExit.Decision;
    }

    // A departed player takes no more actions. Combat already in progress finishes in TableCombat.
    internal void FinishDepartedTurn()
    {
        ReadOnlySpan<TurnStep> remaining =
        [
            TurnStep.Draw, TurnStep.PrecombatMain, TurnStep.BeginningOfCombat, TurnStep.DeclareAttackers,
            TurnStep.EndOfCombat, TurnStep.PostcombatMain, TurnStep.EndStep,
        ];
        foreach (var step in remaining)
        {
            if (!_game.Finished && step > _lastStep)
            {
                if (step == TurnStep.EndStep && _game.HasEachEndStep)
                {
                    AdvanceTurnAction(() => _game.FireEndStep(_game.Seats[_active]), step);
                }
                else
                {
                    AdvanceTurnAction(static () => { }, step);
                }
            }
        }
    }

    // Turn-based actions do not use the stack. Their triggers wait for the next priority window.
    internal void AdvanceTurnAction(Action action, TurnStep finalStep = TurnStep.Draw)
    {
        if (_advancing || _stack.Depth != 0 || _stack.Stopped)
        {
            throw new InvalidOperationException("A turn action requires an idle stack.");
        }

        _advancing = true;
        try
        {
            _root = 0;
            action();
            if (!_game.Finished)
            {
                PassPriority(finalStep);
            }
        }
        finally
        {
            _advancing = false;
        }
    }

    internal bool PassPriority(TurnStep step)
    {
        RequireActiveAction();
        // Directly scheduled combat also owns the priority loop. A spell cast by
        // a resolving trigger must join that loop, even outside AdvanceTurnAction.
        bool advancing = _advancing;
        _advancing = true;
        _lastStep = step;
        CurrentStep = step;
        try
        {
            if (RecordTrace)
            {
                _trace.Add($"Priority {step}");
            }
            Exit = _stack.PassTurnStep(resumeMain: step is TurnStep.PrecombatMain or TurnStep.PostcombatMain);
            if (Exit == StackExit.Stopped)
            {
                _game.StopStackPilot();
            }
            // A main-phase decision returns priority without ending the phase. Only
            // consecutive passes on an empty stack end the step for everyone (CR 106.4).
            if (Exit is not (StackExit.AllPassed or StackExit.ActiveDeparted))
            {
                return false;
            }
            foreach (var seat in _game.Seats)
            {
                seat.Player.Mana.ClearFloating();
            }
            return true;
        }
        finally
        {
            CurrentStep = null;
            _advancing = advancing;
        }
    }

    internal void RequireActiveAction()
    {
        if (!_advancing && !(UseCardModels && _game.Seats[_active].MainPhase))
        {
            throw new NotSupportedException("The stack pilot supports events only during a stack or turn action.");
        }
    }

    internal void ObserveLife(ReadOnlySpan<TableGame.LifeChange> changes, bool byCombo)
    {
        foreach (var change in changes)
        {
            if (change.Amount < 0)
            {
                _causes[change.Seat] = change with { ByCombo = byCombo };
            }
            if (RecordTrace)
            {
                _trace.Add($"Life seat={change.Seat} amount={change.Amount}");
            }
        }
    }

    // Damage belongs to this battlefield object. Leaving and reentering creates a new one.
    internal int MarkDamage(GoldfishPlayer.Permanent creature, int amount) =>
        _markedDamage[creature] = _markedDamage.GetValueOrDefault(creature) + amount;

    internal int MarkedDamage(GoldfishPlayer.Permanent creature) => _markedDamage.GetValueOrDefault(creature);

    internal void ClearDamage() => _markedDamage.Clear();

    private bool CheckCreatureDamage()
    {
        List<(GoldfishPlayer Player, List<GoldfishPlayer.Permanent> Dying)>? deaths = null;
        foreach (var seat in _game.Seats)
        {
            if (seat.Loss is not null)
            {
                continue;
            }
            List<GoldfishPlayer.Permanent>? dying = null;
            foreach (var permanent in seat.Player.Board)
            {
                // Infect reduces toughness with counters that remain after cleanup.
                int damage = _markedDamage.GetValueOrDefault(permanent);
                if (permanent.Creature && (damage > 0 || permanent.PowerCounters < 0 || permanent.TemporaryToughness < 0)
                    && TableCombat.HasLethalDamage(seat.Player, permanent, damage))
                {
                    (dying ??= []).Add(permanent);
                }
            }
            if (dying is not null)
            {
                (deaths ??= []).Add((seat.Player, dying));
            }
        }
        if (deaths is null)
        {
            return false;
        }

        // All listeners see the same board before any of these creatures leave.
        foreach (var (player, dying) in deaths)
        {
            player.QueueCreatureDeaths(dying);
        }
        foreach (var (player, dying) in deaths)
        {
            player.PutInGraveyard(dying);
        }
        return true;
    }

    bool IGoldfishStackHost<Item>.ApplyStateBasedActions()
    {
        bool sacrificed = false;
        foreach (var seat in _game.Seats)
        {
            if (seat.Loss is null)
            {
                sacrificed |= seat.Player.RemoveUnattachedAuras();
            }
            if (seat.Loss is null && seat.Player.HasLandSagas)
            {
                sacrificed |= seat.Player.SacrificeCompletedSagas();
            }
        }
        bool creaturesDied = CheckCreatureDamage();
        bool changed = _game.CheckStackLosses(_causes, _emptyDraws);
        if (RecordTrace && changed)
        {
            _trace.Add("Loss wave");
        }
        return sacrificed || creaturesDied || changed;
    }

    bool IGoldfishStackHost<Item>.IsAlive(int seat) => _game.Seats[seat].Loss is null;
    bool IGoldfishStackHost<Item>.Finished => _game.Finished;
}
