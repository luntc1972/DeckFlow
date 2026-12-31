using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishStackPilot
{
    /// <summary>A null permanent denotes the player. A permanent reference identifies a single battlefield stay.</summary>
    internal readonly record struct Aim(TableGame.Seat Controller, GoldfishPlayer.Permanent? Permanent = null);

    internal sealed record TargetedSpell(IReadOnlyList<Aim> Chosen);

    private readonly record struct TargetResponse(TableGame.Seat Caster, int CardId, Aim Target);
    private Queue<TargetResponse>? _targetResponses;

    private const string BounceOne = "Return target creature to its owner's hand.";
    private const string BounceAndDraw = BounceOne + "\nDraw a card.";
    private const string BounceTwo = "Return two target creatures to their owners' hands.";
    private const string BounceOptional = "Return up to two target creatures to their owners' hands.";
    private const string BouncePlayer = "Return all nonland permanents target player controls to their owner's hand.";
    private const string Blink = "Exile target creature you control, then return that card to the battlefield under your control.";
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
        if (card.OracleText == BounceAndDraw)
        {
            return card.Types == CardType.Instant && card.Effects is [var draw]
                && draw == new Effect(EffectKind.Draw, Trigger.Resolution, 1);
        }
        if (card.Effects.Count != 0)
        {
            return false;
        }
        return card.OracleText switch
        {
            BounceOne => SimpleInstant(card, ManaColor.Blue),
            Blink => SimpleInstant(card, ManaColor.White),
            BouncePlayer => card.Types == CardType.Sorcery && card.TableInteraction.Kind == TableRemoval.Kind.PlayerBounce,
            BounceTwo or BounceOptional => card.Types == CardType.Sorcery,
            _ => false,
        };
    }

    private static bool SimpleInstant(GoldfishCard card, ManaColor color) =>
        card.Types == CardType.Instant && card.CastingCost is { Generic: 0, Symbols: [var symbol] }
        && symbol == new Symbol(color);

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

    // Each supported bounce is a single blue instant. Preflight their combined cost so two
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
            if (player.Card(id).OracleText != BounceOne || !player.MayCast(id))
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
            if (!CanAnnounce(caster, id, chosen) || player.Card(id).OracleText is not (Blink or BounceOne)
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
        player.TakeFromOrigin(id);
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
        bool countValid = card.OracleText switch
        {
            BounceTwo => targets.Length == 2,
            BounceOptional => targets.Length <= 2,
            BouncePlayer or BounceOne or BounceAndDraw or Blink => targets.Length == 1,
            _ => false,
        };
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
        if (card.OracleText == BouncePlayer)
        {
            return target.Permanent is null;
        }
        return target.Permanent is { Removed: false } permanent
            && owner.Player.Board.Contains(permanent)
            && (card.OracleText != Blink || owner == caster)
            && CreatureTarget.Matches(owner, permanent, caster);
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
            else if (card.OracleText == Blink)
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
        if (card.OracleText == BounceAndDraw)
        {
            GoldfishEffects.ApplyEffect(caster.Player, card.Effects[0], null);
        }
        return StackOutcome.Resolved;
    }
}
