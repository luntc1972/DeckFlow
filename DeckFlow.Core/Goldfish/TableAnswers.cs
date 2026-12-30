using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class TableGame
{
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

    private bool AnswerSpell(Seat caster, GoldfishCard spell, bool wins = false, TableRemoval.Target target = default)
    {
        if (Finished)
        {
            return false;
        }

        Seat? owner = target.Controller;
        Permanent? permanent = target.Permanent;
        bool protectsCore = target.Removal.Kind == TableRemoval.Kind.Targeted
            && owner is not null && permanent is not null && IsCorePermanent(owner, permanent);
        bool counterable = !TableCounterspell.CannotBeCountered(spell);
        bool ordinaryCounter = counterable && (wins || spell.ManaValue >= 5);
        bool overloadedBounce = target.Removal.Kind == TableRemoval.Kind.OpponentsBounce;
        if (!protectsCore && !ordinaryCounter && !overloadedBounce)
        {
            return false;
        }

        foreach (Seat seat in AnsweringSeats(caster))
        {
            bool defending = protectsCore && seat == owner;
            bool defendingBoard = overloadedBounce && seat.Player.Board.Any(piece => !piece.Land && IsCorePermanent(seat, piece));
            if (counterable && (defending || defendingBoard || (ordinaryCounter && (wins || OpponentWithHighestThreat(seat) == caster)))
                && TryCounterSpell(seat, caster, spell))
            {
                if (defending)
                {
                    seat.CoreRemovalCounterspellsUsed++;
                }

                return true;
            }

            if (defending && TryHeroicIntervention(seat, permanent!, target.Removal))
            {
                seat.CoreRemovalHeroicInterventionsUsed++;
                return true;
            }
        }

        return false;
    }

    private static bool IsCorePermanent(Seat owner, Permanent permanent) =>
        !permanent.Removed && (owner.Player.IsCommander(permanent.Id) || owner.Player.Policy.IsPiece(permanent.Id));

    private bool CanReserveTargetedRemoval(Seat seat, GoldfishCard card)
    {
        if (!card.Types.HasFlag(CardType.Instant) || card.TableInteraction.Kind != TableRemoval.Kind.Targeted)
        {
            return false;
        }

        foreach (Seat opponent in AnsweringSeats(seat))
        {
            if (opponent.Player.Board.Any(commander => commander.Creature && !commander.Removed
                && opponent.Player.IsCommander(commander.Id) && HasAttackTrigger(commander)
                && card.TableInteraction.Matches(opponent, commander, seat)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryCounterSpell(Seat seat, Seat caster, GoldfishCard spell)
    {
        GoldfishPlayer player = seat.Player;
        foreach (int id in player.HandWithFreeAnswersFirst())
        {
            GoldfishCard answer = player.Card(id);
            if (!player.MayCast(id) || !TableCounterspell.Matches(answer, spell)
                || (!player.Mana.Pay(player.CostToPay(id, out int tax), tax, effectLife: GoldfishPolicy.LifeLoss(player, id))
                    && !TryPayCounterspellSacrifice(player, answer)))
            {
                continue;
            }

            caster.SpellsCountered++;
            seat.CounterspellsUsed++;
            player.TakeFromOrigin(id);
            player.Resolve(id);
            if (caster.Loss is null && TableCounterspell.GivesCasterBird(answer))
            {
                GoldfishEffects.CreateToken(caster.Player, 2, evasive: true, subtypes: ["Bird"], toughness: 2, colors: ManaColor.Blue);
            }

            return true;
        }

        return false;
    }

    private static bool TryPayCounterspellSacrifice(GoldfishPlayer player, GoldfishCard answer)
    {
        if (!TableCounterspell.CanSacrificeBlueCreature(answer))
        {
            return false;
        }

        Permanent? creature = player.Board
            .Where(piece => !piece.Removed && piece.Id >= 0 && piece.Creature && piece.Card.CreatureColors.HasFlag(ManaColor.Blue))
            .MinBy(piece => player.IsCommander(piece.Id));
        if (creature is null)
        {
            return false;
        }

        player.RemoveCreatures([creature]);
        return true;
    }

    private bool ResolveComboPieces(Seat caster, ReadOnlySpan<int> pending, List<Permanent>? boardPieces, ReadOnlySpan<int> tapPieces)
    {
        GoldfishPlayer player = caster.Player;
        using var castScope = player.Driver.DeferCastTriggers();
        var pieces = boardPieces ?? new List<Permanent>();
        if (pending.IsEmpty && AnswerComboWithRemoval(caster, pieces))
        {
            return false;
        }

        for (int i = 0; i < pending.Length; i++)
        {
            int id = pending[i];
            GoldfishCard spell = player.Card(id);
            if (!ComboIntact(caster, pieces, tapPieces) || !ComboPieceAvailable(player, id)
                || !player.Mana.Pay(player.CostToPay(id, out int tax), tax, reserve: RemainingCost(player, pending[(i + 1)..]),
                    unavailable: tapPieces, effectLife: GoldfishPolicy.LifeLoss(player, id), persistentReserve: false))
            {
                return false;
            }

            player.TakeFromOrigin(id);
            bool last = i == pending.Length - 1;
            if (AnswerSpell(caster, player.Mana.ApplyPaidSpellProtection(spell), wins: last))
            {
                caster.CombosStopped++;
                return false;
            }

            bool removed = last && AnswerComboWithRemoval(caster, pieces);
            if (Finished || caster.Loss is not null)
            {
                return false;
            }

            player.Resolve(id);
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

        return ComboIntact(caster, pieces, tapPieces);
    }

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

    private static bool ComboPieceAvailable(GoldfishPlayer player, int id) =>
        id < player.CommanderCount ? !player.CommanderInPlay[id] : player.Hand.Contains(id);

    private static Cost? RemainingCost(GoldfishPlayer player, ReadOnlySpan<int> pending)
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

    private static bool HasAttackTrigger(Permanent commander) =>
        commander.Card.Effects.Any(effect => commander.IsActive(effect)
            && (GoldfishEffects.Matches(effect.Trigger, Trigger.SelfAttack) || effect.Trigger == Trigger.CommanderEntersOrAttacks))
        || (commander.Card.Search is { } search && search.MinimumCharge <= commander.Charge
            && GoldfishEffects.Matches(search.Trigger, Trigger.SelfAttack));

    internal static bool TryInstantRemoval(Seat seat, Seat owner, Permanent permanent)
        => TryInstantRemoval(seat, owner, permanent, out _);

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
                || !removal.Matches(owner, permanent, seat)
                || !player.Mana.Pay(player.CostToPay(id, out int tax), tax, reserve: player.Policy.TableReserve(excluded: id),
                    effectLife: GoldfishPolicy.LifeLoss(player, id)))
            {
                continue;
            }

            cast = true;
            return player.Cast(id, target: new TableRemoval.Target(owner, permanent, removal, seat)) && permanent.Removed;
        }

        return false;
    }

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
