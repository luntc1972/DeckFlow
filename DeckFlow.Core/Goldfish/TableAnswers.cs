using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Coordinates table spell answers and removal during combat and combo attempts.</summary>
internal sealed partial class TableGame
{
    /// <summary>Enumerates eligible opponents in table order for a response window.</summary>
    private IEnumerable<Seat> AnsweringSeats(Seat caster)
    {
        int start = Array.IndexOf(Order, _active?.Position ?? caster.Position);
        for (int offset = 0; offset < Order.Length; offset++)
        {
            Seat seat = Seats[Order[(start + offset) % Order.Length]];
            if (seat != caster && seat.Loss is null)
            {
                yield return seat;
            }
        }
    }

    /// <summary>Offers legal counters and protection for the pending spell's chosen target.</summary>
    private bool AnswerSpell(Seat caster, GoldfishCard spell, bool wins = false, TableRemoval.Target target = default)
    {
        StackPilot?.RejectLegacyDispatch();
        if (Finished)
        {
            return false;
        }

        Seat? owner = target.Controller;
        Permanent? permanent = target.Permanent;
        bool protectsCore = target.Removal.Kind == TableRemoval.Kind.Targeted
            && owner is not null && permanent is not null && IsCorePermanent(owner, permanent);
        bool counterable = !TableCounterspell.CannotBeCountered(spell) && !caster.Player.SpellsUncounterable();
        bool ordinaryCounter = wins || IsCounterThreat(spell);
        bool overloadedBounce = target.Removal.Kind == TableRemoval.Kind.OpponentsBounce;
        if (!protectsCore && !ordinaryCounter && !overloadedBounce)
        {
            return false;
        }

        foreach (Seat seat in AnsweringSeats(caster))
        {
            bool defending = protectsCore && seat == owner;
            bool defendingBoard = overloadedBounce && seat.Player.Board.Any(piece => !piece.Land && IsCorePermanent(seat, piece));
            if ((defending || defendingBoard || (ordinaryCounter && (wins || OpponentWithHighestThreat(seat) == caster)))
                && TryCounterSpell(seat, caster, spell, counterable))
            {
                if (defending)
                {
                    seat.CoreRemovalCounterspellsUsed++;
                }

                return true;
            }

            if (defending)
            {
                if (TryProtectPermanent(seat, permanent!))
                {
                    return true;
                }
                // A return trigger still needs the original destruction to resolve.
                TryGrantDeathReturn(seat, permanent!, target.Removal);
            }
        }

        return false;
    }

    internal static bool IsCounterThreat(GoldfishCard spell) => spell.ManaValue >= 5;

    /// <summary>Identifies a surviving commander or registered combo piece worth protecting.</summary>
    internal static bool IsCorePermanent(Seat owner, Permanent permanent) =>
        !permanent.Removed && (owner.Player.IsCommander(permanent.Id) || owner.Player.Policy.IsPiece(permanent.Id));

    /// <summary>Checks whether the removal spell can answer a relevant opposing threat.</summary>
    private bool CanReserveTargetedRemoval(Seat seat, GoldfishCard card)
    {
        if (!card.Types.HasFlag(CardType.Instant) || card.TableInteraction.Kind != TableRemoval.Kind.Targeted)
        {
            return false;
        }

        foreach (Seat opponent in AnsweringSeats(seat))
        {
            if (opponent.Player.Board.Any(commander => commander.Creature && !commander.Removed
                && !commander.Card.HasDefender && opponent.Player.IsCommander(commander.Id) && HasAttackTrigger(commander)
                && card.TableInteraction.Matches(opponent, commander, seat)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Tries to pay for and cast a supported counter against the pending spell.</summary>
    private static bool TryCounterSpell(Seat seat, Seat caster, GoldfishCard spell, bool counterable)
    {
        GoldfishPlayer player = seat.Player;
        foreach (int id in player.HandWithFreeAnswersFirst())
        {
            GoldfishCard answer = player.Card(id);
            bool returns = TableCounterspell.Response(answer)?.ReturnToHand == true;
            if ((!counterable && !returns) || !player.MayCast(id) || !TableCounterspell.Matches(answer, spell)
                || !PrepareCounterPayment(player, id, out var cost, out int tax, out var sacrifice)
                || !player.Mana.Pay(cost, tax, effectLife: GoldfishPolicy.LifeLoss(player, id)))
            {
                continue;
            }
            if (sacrifice is not null)
            {
                player.RemoveCreatures([sacrifice]);
            }
            seat.CounterspellsUsed++;
            player.TakeFromOrigin(id);
            player.Resolve(id);
            ApplyCounterRider(caster, player, answer, spell);
            if (returns)
            {
                caster.Game._returnSpellCaster = caster.Player;
            }
            else
            {
                caster.SpellsCountered++;
            }
            return true;
        }
        return false;
    }

    /// <summary>Choose a legal alternative without sacrificing a creature until the scheduler accepts the spell.</summary>
    internal static bool PrepareCounterPayment(GoldfishPlayer player, int id, out Cost cost, out int tax, out Permanent? sacrifice)
    {
        sacrifice = null;
        cost = player.CostToPay(id, out tax);
        int life = GoldfishPolicy.LifeLoss(player, id);
        if (player.Mana.Pay(cost, tax, spend: false, effectLife: life))
        {
            return true;
        }
        ManaColor color = TableCounterspell.Response(player.Card(id))?.Sacrifice ?? ManaColor.None;
        if (color == ManaColor.None)
        {
            return false;
        }
        sacrifice = player.Board
            .Where(piece => !piece.Removed && piece.Id >= 0 && piece.Creature && piece.Card.CreatureColors.HasFlag(color))
            .MinBy(piece => player.IsCommander(piece.Id));
        cost = player.CostToPay(id, out tax, out _, alternativeCost: new Cost());
        return sacrifice is not null && player.Mana.Pay(cost, tax, spend: false, effectLife: life);
    }

    /// <summary>Pays for and resolves pending combo spells while allowing legal opposing answers.</summary>
    private bool ResolveComboPieces(Seat caster, ReadOnlySpan<int> pending, List<Permanent>? boardPieces, ReadOnlySpan<int> tapPieces)
    {
        GoldfishPlayer player = caster.Player;
        var pilot = StackPilot;
        using var castScope = pilot is null ? player.Driver.DeferCastTriggers() : default;
        var pieces = boardPieces ?? new List<Permanent>();
        if (pending.IsEmpty && (pilot is null ? AnswerComboWithRemoval(caster, pieces)
            : !ComboIntact(caster, pieces, tapPieces) || !pilot.ComboWindow(caster, pieces)))
        {
            return false;
        }

        for (int i = 0; i < pending.Length; i++)
        {
            int id = pending[i];
            GoldfishCard spell = player.Card(id);
            GoldfishPlayer.GraveyardTarget? reanimation = null;
            TableRemoval.Target target = default;
            Permanent? modeTarget = null;
            Cost? remaining = RemainingCost(player, pending[(i + 1)..]);
            if (!ComboIntact(caster, pieces, tapPieces) || player.CannotCastSpells || !ComboPieceAvailable(player, id)
                || (spell.TableInteraction.SubtypeSweep is not null
                    && !caster.SelectSubtypeSweep(spell.TableInteraction, out target, pieces))
                || (spell.SpellMode is { HasRemoval: true } && !player.Driver.ChooseInteraction(spell, ref target, false))
                || !player.PrepareReanimation(spell, ref reanimation)
                || (!target.IsModal && !player.TrySelectSpellTarget(spell, out modeTarget, pieces))
                || !player.TrySelectPlayerTarget(spell, id, out int? playerTarget)
                || !player.PayCastCost(id, ref spell, modeTarget, player.CostToPay(id, out int tax), tax, reserve: remaining,
                    unavailable: tapPieces, effectLife: GoldfishPolicy.LifeLoss(player, id) + target.DeathLoss(), persistentReserve: false))
            {
                return false;
            }

            bool last = i == pending.Length - 1;
            if (pilot is not null)
            {
                if (!pilot.CastModel(caster, id, player.Mana.ApplyPaidSpellProtection(spell),
                    target: target, remaining: remaining, unavailable: tapPieces.ToArray(), wins: last, modeTarget: modeTarget,
                    reanimation: reanimation))
                {
                    if (pilot.RootOutcome is StackOutcome.Countered or StackOutcome.ReturnedToHand)
                    {
                        caster.CombosStopped++;
                    }
                    return false;
                }
                if (pieces.Any(piece => piece.Removed))
                {
                    caster.CombosStopped++;
                    return false;
                }
                if (spell.IsPermanent)
                {
                    if (player.Board.Find(permanent => permanent.Id == id) is not { } entered)
                    {
                        return false;
                    }
                    pieces.Add(entered);
                }
                continue;
            }

            spell = player.AnnounceCast(spell, reserve: remaining, unavailable: tapPieces);
            int charge = player.SunburstCharge(spell);
            int sweepX = player.TakeFromOrigin(id, remaining, tapPieces, modeTarget: modeTarget,
                reanimation: reanimation, playerTarget: playerTarget, interaction: target, announced: spell);
            if (AnswerSpell(caster, player.Mana.ApplyPaidSpellProtection(spell), wins: last, target: target)
                || (target.IsModal ? !target.IsLegal : !player.LegalSpellTarget(spell, modeTarget))
                || !player.LegalPlayerTarget(spell, playerTarget)
                || !player.LegalReanimationTarget(spell, reanimation))
            {
                FinishAnsweredSpell(player, id);
                caster.CombosStopped++;
                return false;
            }

            bool removed = last && AnswerComboWithRemoval(caster, pieces);
            if (Finished || caster.Loss is not null)
            {
                return false;
            }

            target.Resolve();
            player.Resolve(id, charge: charge, modeTarget: modeTarget, sweepX: sweepX,
                reanimation: reanimation, playerTarget: playerTarget, removalMode: target.IsModal, announced: spell);
            if (spell.IsPermanent && player.Board.Find(permanent => permanent.Id == id) is { } piece)
            {
                pieces.Add(piece);
            }
            else if (spell.IsPermanent)
            {
                return false;
            }

            if (removed)
            {
                return false;
            }
        }

        if (pilot is not null && pending.IsEmpty && pieces.Any(piece => piece.Removed))
        {
            caster.CombosStopped++;
        }
        return ComboIntact(caster, pieces, tapPieces);
    }

    /// <summary>Checks that the required creatures and other combo pieces remain available.</summary>
    private bool ComboIntact(Seat caster, List<Permanent> pieces, ReadOnlySpan<int> tapPieces)
    {
        if (Finished || caster.Loss is not null)
        {
            return false;
        }

        foreach (Permanent piece in pieces)
        {
            if (piece.Removed || (tapPieces.Contains(piece.Id) && piece.Tapped))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks whether the next combo piece is still available in a permitted source zone.</summary>
    internal static bool ComboPieceAvailable(GoldfishPlayer player, int id) =>
        id < player.CommanderCount ? !player.CommanderInPlay[id] : player.Hand.Contains(id);

    /// <summary>Builds the combined mana reserve for combo spells that are still pending.</summary>
    internal static Cost? RemainingCost(GoldfishPlayer player, ReadOnlySpan<int> pending)
    {
        if (pending.IsEmpty)
        {
            return null;
        }

        int generic = 0;
        int life = 0;
        var symbols = new List<Symbol>();
        foreach (int id in pending)
        {
            Cost cost = player.CostToPay(id, out int tax);
            generic += cost.Generic + tax;
            life += cost.Life + GoldfishPolicy.LifeLoss(player, id);
            symbols.AddRange(cost.Symbols);
        }

        return new Cost { Generic = generic, Life = life, Symbols = symbols };
    }

    /// <summary>Allows opponents to try to remove a permanent required by the current combo.</summary>
    private bool AnswerComboWithRemoval(Seat caster, List<Permanent> pieces)
    {
        if (Finished || caster.Loss is not null || pieces.Count == 0)
        {
            return false;
        }

        foreach (Seat seat in AnsweringSeats(caster))
        {
            foreach (Permanent piece in pieces)
            {
                if (TryInstantRemoval(seat, caster, piece))
                {
                    caster.CombosStopped++;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Opens a precombat removal window for commanders with supported attack triggers.</summary>
    private bool AnswerAttackTriggerCommanders(Seat attacker, Permanent[] ready)
    {
        bool attempted = false;
        foreach (Permanent commander in ready)
        {
            if (Finished || attacker.Loss is not null)
            {
                break;
            }

            if (commander.Removed || commander.Tapped || !attacker.Player.IsCommander(commander.Id)
                || !HasAttackTrigger(commander))
            {
                continue;
            }

            foreach (Seat seat in AnsweringSeats(attacker))
            {
                if (Finished || attacker.Loss is not null || commander.Removed)
                {
                    break;
                }

                bool removed = TryInstantRemoval(seat, attacker, commander, out bool cast);
                if (cast)
                {
                    attacker.PrecombatCommanderRemovalAttempts++;
                    attempted = true;
                }

                if (removed)
                {
                    break;
                }
            }
        }

        return attempted;
    }

    /// <summary>Identifies effect profiles that can produce a supported attack trigger.</summary>
    internal static bool HasAttackTrigger(Permanent commander) =>
        commander.Card.Effects.Any(effect => commander.IsActive(effect)
            && (GoldfishEffects.Matches(effect.Trigger, Trigger.SelfAttack) || effect.Trigger == Trigger.CommanderEntersOrAttacks))
        || (commander.Card.Search is { } search && search.MinimumCharge <= commander.Charge
            && GoldfishEffects.Matches(search.Trigger, Trigger.SelfAttack));

    /// <summary>Attempts legal instant removal against a specified opposing permanent.</summary>
    internal static bool TryInstantRemoval(Seat seat, Seat owner, Permanent permanent)
        => TryInstantRemoval(seat, owner, permanent, out _);

    /// <summary>Attempts legal instant removal against a specified opposing permanent.</summary>
    private static bool TryInstantRemoval(Seat seat, Seat owner, Permanent permanent, out bool cast)
    {
        cast = false;
        if (seat.Loss is not null || owner.Loss is not null || permanent.Removed || seat.Player.Driver.Finished)
        {
            return false;
        }

        GoldfishPlayer player = seat.Player;
        if (!player.Hand.Any(id =>
        {
            GoldfishCard spell = player.Card(id);
            return spell.Types.HasFlag(CardType.Instant)
                && spell.TableInteraction.Kind == TableRemoval.Kind.Targeted
                && spell.TableInteraction.Matches(owner, permanent, seat);
        }))
        {
            return false;
        }

        foreach (int id in player.HandWithFreeAnswersFirst())
        {
            GoldfishCard spell = player.Card(id);
            var removal = spell.TableInteraction;
            if (!spell.Types.HasFlag(CardType.Instant) || removal.Kind != TableRemoval.Kind.Targeted
                || !removal.Matches(owner, permanent, seat))
            {
                continue;
            }

            var target = new TableRemoval.Target(owner, permanent, removal.ForTarget(owner, permanent, seat), seat);
            if (!player.Mana.Pay(player.CostToPay(id, out int tax), tax, reserve: player.Policy.TableReserve(excluded: id),
                    effectLife: GoldfishPolicy.LifeLoss(player, id) + target.DeathLoss()))
            {
                continue;
            }

            cast = true;
            return player.Cast(id, target: target)
                && (permanent.Removed || !owner.Player.Board.Contains(permanent));
        }

        return false;
    }

    /// <summary>Eliminates remaining opponents for the seat that completed a proven immediate-win combo.</summary>
    private void WinByCombo(Seat caster)
    {
        foreach (Seat seat in Seats)
        {
            if (seat != caster)
            {
                Eliminate(seat, TableLossCause.Combo, caster.Position);
            }
        }

        CheckOutcome();
    }
}
