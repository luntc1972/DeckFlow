using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishStackPilot
{
    /// <summary>A null permanent denotes the player. A permanent reference identifies a single battlefield stay.</summary>
    internal readonly record struct Aim(TableGame.Seat Controller, GoldfishPlayer.Permanent? Permanent = null);

    internal sealed record TargetedSpell(IReadOnlyList<Aim> Chosen);

    private readonly record struct TargetResponse(TableGame.Seat Caster, int CardId, Aim Target);
    private Queue<TargetResponse>? _targetResponses;

    private static readonly TableRemoval.Interaction CreatureTarget = new(TableRemoval.Kind.Targeted, TableRemoval.Victims.Creature);

    private static bool SupportsTargeted(GoldfishCard card)
    {
        if (card.Rules.Count != 0 || card.CastingCost is not { IsPayable: true, HasX: false, Life: 0 })
        {
            return false;
        }
        if (!card.IsInstantOrSorcerySpell)
        {
            return card is
            {
                IsBasicLand: true, IsLand: true, Types: CardType.Land, OracleText: "", Effects.Count: 0,
                LandMana: { Colors: ManaColor.White, Amount: 1 }
            };
        }
        if (card.TypedTarget is not { } rule || !rule.Matches(card))
        {
            return false;
        }
        if (rule.Draw > 0)
        {
            return card.Effects is [var draw] && draw == new Effect(EffectKind.Draw, Trigger.Resolution, rule.Draw);
        }
        if (card.Effects.Count != 0)
        {
            return false;
        }
        if (rule.Removal is not null)
        {
            return rule == card.TableInteraction.TargetRule;
        }
        if (rule.Target == GoldfishTargetProfile.Subject.Player)
        {
            return card.TableInteraction.Kind == TableRemoval.Kind.PlayerBounce;
        }
        return !rule.AllowsResponse || (card.CastingCost is { Generic: 0, Symbols: [var symbol] }
            && symbol == new Symbol(rule.ResponseColor));
    }

    /// <summary>Announces a free, scripted main-phase spell and fixes its chosen targets before any responses.</summary>
    internal bool CastTargeted(TableGame.Seat caster, int id, params Aim[] targets)
    {
        if (_advancing || caster.Game != _game || !caster.MainPhase || caster.Position != _active)
        {
            throw new InvalidOperationException("Targeted roots require the active pilot's main phase.");
        }
        if (!CanAnnounce(caster, id, targets))
        {
            return false;
        }
        var spell = new TargetedSpell(targets.ToArray());
        return AdvanceRoot(() => CommitTargeted(caster, id, spell, pay: false));
    }

    /// <summary>Proposes a paid instant at the specified seat's next priority window.</summary>
    internal void QueueTargetedResponse(TableGame.Seat caster, int id, Aim target)
    {
        if (caster.Game != _game)
        {
            throw new ArgumentException("A response belongs to this table.", nameof(caster));
        }
        (_targetResponses ??= new()).Enqueue(new TargetResponse(caster, id, target));
    }

    private (TableGame.Seat Defender, Func<Aim?> Choose)? _combatDefense;

    internal bool PassBlockers(TableGame.Seat defender, Func<Aim?> choose)
    {
        _combatDefense = (defender, choose);
        try
        {
            return PassPriority(TurnStep.DeclareBlockers);
        }
        finally
        {
            _combatDefense = null;
        }
    }

    internal static bool CanBounce(TableGame.Seat owner, GoldfishPlayer.Permanent creature, TableGame.Seat caster) =>
        !owner.ProtectedUntilUntap && !creature.Removed && CreatureTarget.Matches(owner, creature, caster);

    // Each supported defensive bounce is a one-mana instant. Preflight their combined cost so two
    // proposals cannot count the same untapped source. Real payments still happen one at a time.
    internal (int First, int Count) CombatBounces(TableGame.Seat seat, int limit)
    {
        if (!_useTablePolicy || seat.Loss is not null)
        {
            return default;
        }

        var player = seat.Player;
        int first = -1;
        int count = 0;
        Cost? total = null;
        foreach (int id in player.Hand)
        {
            if (player.Card(id).TypedTarget is not
                { Action: GoldfishTargetProfile.Operation.Bounce, Target: GoldfishTargetProfile.Subject.Creature, AllowsResponse: true }
                || !SupportsTargeted(player.Card(id)) || !player.MayCast(id))
            {
                continue;
            }
            var cost = player.CostToPay(id, out int tax);
            var combined = total is null ? cost : new Cost
            {
                Generic = total.Generic + cost.Generic,
                Symbols = [.. total.Symbols, .. cost.Symbols],
                Life = total.Life + cost.Life,
            };
            if (!cost.IsPayable || !player.Mana.Pay(combined, tax, spend: false))
            {
                continue;
            }
            if (count == 0)
            {
                first = id;
            }
            if (++count == limit)
            {
                break;
            }
            total = combined with { Generic = combined.Generic + tax };
        }
        return (first, count);
    }

    private HashSet<(int Seat, GoldfishPlayer.Permanent Commander)>? _precombatAttempts;

    // Let combat-start triggers finish first. A removal spell can itself be answered.
    // Each seat gets one attempt per commander instance, as in the table answer policy.
    private bool TryRemoveAttackCommander(TableGame.Seat seat)
    {
        if (!UseCardModels || CurrentStep != TurnStep.BeginningOfCombat || _stack.Depth != 0
            || seat.Position == _active || seat.Loss is not null || seat.Player.Hand.Count == 0)
        {
            return false;
        }
        var attacker = _game.Seats[_active];
        if (attacker.Loss is not null || attacker.ProtectedUntilUntap)
        {
            return false;
        }
        var player = seat.Player;
        foreach (var commander in attacker.Player.Board)
        {
            if (!commander.Creature || commander.Removed || commander.Tapped || !attacker.Player.IsCommander(commander.Id)
                || !attacker.Player.Ready(commander) || !TableGame.HasAttackTrigger(commander)
                || _precombatAttempts?.Contains((seat.Position, commander)) == true)
            {
                continue;
            }
            foreach (int id in player.HandWithFreeAnswersFirst())
            {
                var spell = player.Card(id);
                var removal = spell.TableInteraction;
                if (!spell.Types.HasFlag(CardType.Instant) || removal.Kind != TableRemoval.Kind.Targeted
                    || !removal.Matches(attacker, commander, seat) || !player.MayCast(id))
                {
                    continue;
                }
                var target = new TableRemoval.Target(attacker, commander, removal.ForTarget(attacker, commander, seat), seat);
                if (!player.Driver.ChooseInteraction(spell, ref target, false) || !target.LegalPermanentTarget)
                {
                    continue;
                }
                var cost = player.CostToPay(id, out int tax);
                var reserve = player.Policy.TableReserve(excluded: id);
                int loss = GoldfishPolicy.LifeLoss(player, id) + target.DeathLoss();
                bool Pay(bool spend) => player.Mana.Pay(cost, tax, spend: spend, reserve: reserve, unavailable: [id], effectLife: loss);

                if (Pay(false) && CastModel(seat, id, spell, target: target, commitPayment: () => Pay(true)))
                {
                    (_precombatAttempts ??= []).Add((seat.Position, commander));
                    attacker.PrecombatCommanderRemovalAttempts++;
                    return true;
                }
            }
        }
        return false;
    }

    private bool TryDefendCombat(TableGame.Seat seat)
    {
        if (_stack.Depth != 0 || _combatDefense is not { } defense || defense.Defender != seat
            || CombatBounces(seat, 1) is not { Count: 1, First: var id } || defense.Choose() is not { } target
            || !CanAnnounce(seat, id, [target]))
        {
            return false;
        }
        return CommitTargeted(seat, id, new TargetedSpell([target]), pay: true) != 0;
    }

    private bool TryRespondWithTarget(int seat, out bool committed)
    {
        committed = false;
        while (_targetResponses is not null && _targetResponses.TryPeek(out var response))
        {
            var caster = response.Caster;
            if (caster.Loss is not null)
            {
                _targetResponses.Dequeue();
                continue;
            }
            if (caster.Position != seat)
            {
                break;
            }
            var player = caster.Player;
            int id = response.CardId;
            Aim[] chosen = [response.Target];
            if (!CanAnnounce(caster, id, chosen) || player.Card(id).TypedTarget?.AllowsResponse != true
                || !player.Mana.Pay(player.CostToPay(id, out int tax), tax, spend: false))
            {
                _targetResponses.Dequeue();
                if (RecordTrace)
                {
                    _trace.Add($"Reject targeted seat={seat} card={id}");
                }
                continue;
            }

            committed = CommitTargeted(caster, id, new TargetedSpell(chosen), pay: true) != 0;
            if (committed)
            {
                _targetResponses.Dequeue();
            }
            return true;
        }
        return false;
    }

    private int CommitTargeted(TableGame.Seat caster, int id, TargetedSpell spell, bool pay)
    {
        int frameId = _stack.Commit(caster.Position, new Item(id, Targeted: spell));
        if (frameId == 0)
        {
            return 0;
        }
        var player = caster.Player;
        if (pay && !player.Mana.Pay(player.CostToPay(id, out int tax), tax))
        {
            throw new InvalidOperationException("A preflighted response payment became unavailable.");
        }
        if (RecordTrace)
        {
            _stack.TryGet(frameId, out var frame);
            _trace.Add($"Commit {frameId} parent={frame.CauseId} seat={caster.Position} card={id} targets={spell.Chosen.Count}");
        }
        player.TakeFromOrigin(id, free: !pay);
        return frameId;
    }

    private static bool CanAnnounce(TableGame.Seat caster, int id, Aim[] targets)
    {
        var player = caster.Player;
        if (player.Driver.Finished || !player.Hand.Contains(id) || !player.MayCast(id))
        {
            return false;
        }

        var card = player.Card(id);
        if (card.TypedTarget is not { } rule || !SupportsTargeted(card))
        {
            return false;
        }
        bool countValid = rule.UpTo ? targets.Length <= rule.Count : targets.Length == rule.Count;
        return countValid && (targets.Length < 2 || targets[0] != targets[1])
            && targets.All(target => IsLegal(caster, card, target));
    }

    private static bool IsLegal(TableGame.Seat caster, GoldfishCard card, Aim target)
    {
        var owner = target.Controller;
        if (owner is null || owner.Game != caster.Game || owner.Loss is not null || owner.ProtectedUntilUntap)
        {
            return false;
        }
        if (card.TypedTarget?.Target == GoldfishTargetProfile.Subject.Player)
        {
            return target.Permanent is null && caster.Game.CanTargetPlayer(caster, owner);
        }
        return target.Permanent is { Removed: false } permanent
            && owner.Player.Board.Contains(permanent)
            && (card.TypedTarget?.Target != GoldfishTargetProfile.Subject.YourCreature || owner == caster)
            && (card.TypedTarget?.Removal is null ? CreatureTarget : card.TableInteraction).Matches(owner, permanent, caster)
            && (card.TypedTarget?.Action != GoldfishTargetProfile.Operation.PhaseOut
                || GoldfishCounterEngineCards.CanTargetFromHand(card, permanent, owner != caster));
    }

    private StackOutcome ResolveTargeted(StackFrame<Item> frame)
    {
        var caster = _game.Seats[frame.Controller];
        var card = Spell(frame);
        var chosen = frame.Payload.Targeted!.Chosen;
        // Check the entire set before moving any object. An optional zero-target cast remains legal.
        var legal = chosen.Where(target => IsLegal(caster, card, target)).ToArray();
        if (chosen.Count != 0 && legal.Length == 0)
        {
            return StackOutcome.AllTargetsIllegal;
        }
        foreach (var target in legal)
        {
            var player = target.Controller.Player;
            if (target.Permanent is not { } permanent)
            {
                new TableRemoval.Target(target.Controller, null, card.TableInteraction, caster).Resolve();
            }
            else if (card.TypedTarget is { Action: GoldfishTargetProfile.Operation.PhaseOut } phase)
            {
                _game.SlipCreature(target.Controller, permanent, phase.PowerCounters, caster);
            }
            else if (card.TypedTarget?.Removal is not null)
            {
                new TableRemoval.Target(target.Controller, permanent, card.TableInteraction, caster).Resolve();
            }
            else if (card.TypedTarget?.Action == GoldfishTargetProfile.Operation.Blink)
            {
                player.RemoveFromBoard(permanent);
                if (permanent.Id >= 0)
                {
                    player.Resolve(permanent.Id);
                }
            }
            else
            {
                player.ReturnToHand(permanent);
            }
        }
        if (card.TypedTarget?.Draw > 0)
        {
            GoldfishEffects.ApplyEffect(caster.Player, card.Effects[0], null);
        }
        return StackOutcome.Resolved;
    }
}
