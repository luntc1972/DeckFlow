namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    // Solo pays for the whole line up front. Check targets in cast order before moving any card.
    internal bool CanChooseComboModes(ReadOnlySpan<int> pending, IReadOnlyList<Permanent>? required)
    {
        HashSet<Permanent>? sacrifices = null;
        for (int i = 0; i < pending.Length; i++)
        {
            var spell = Card(pending[i]);
            if (spell.SpellMode is not { } mode)
            {
                continue;
            }
            if (mode.SacrificeCreature)
            {
                if (LowestValueCreature(sacrifices, required) is not { } victim)
                {
                    return false;
                }
                (sacrifices ??= []).Add(victim);
            }
            else if (mode.RequiresCreature)
            {
                if (Board.Any(piece => CanTargetAlly(spell, piece) && sacrifices?.Contains(piece) != true))
                {
                    continue;
                }
                bool earlier = false;
                foreach (int id in pending[..i])
                {
                    var candidate = Card(id);
                    if (candidate.IsCreature && CanTargetAlly(spell, new Permanent(candidate, id, Driver.Turn, false, false, candidate.Power)))
                    {
                        earlier = true;
                        break;
                    }
                }
                if (!earlier)
                {
                    return false;
                }
            }
            else if (!LegalSpellTarget(spell, null))
            {
                return false;
            }
        }
        return true;
    }

    internal sealed partial class Permanent
    {
        internal int ReturnTappedTurn { get; set; } = -1;
        internal int ReturnTappedCount { get; set; }
    }

    internal void ReturnTapped(GraveyardTarget target)
    {
        if (IsCurrentGraveyardTarget(target) && TakeFromGraveyard(target.CardId))
        {
            Resolve(target.CardId, entersTapped: true);
        }
    }

    internal bool TrySelectSpellTarget(GoldfishCard card, out Permanent? target, IReadOnlyList<Permanent>? protectedPieces = null)
    {
        target = null;
        if (card.SpellMode is { SacrificeCreature: true })
        {
            target = LowestValueCreature(protectedPieces: protectedPieces);
            return target is not null;
        }
        if (card.SpellMode is { Action: GoldfishSpellAction.DamageAndGainLife } damage)
        {
            target = ChooseDamageRecipient(card, damage.Amount);
            return target is not null;
        }
        if (card.SpellMode?.Action == GoldfishSpellAction.GrantDeathReturn)
        {
            target = Board.Where(piece => CanTargetAlly(card, piece)).MaxBy(piece => piece.Card.ManaValue);
            return target is not null;
        }
        if (card.SpellMode is not { RequiresCreature: true })
        {
            return LegalSpellTarget(card, null) || card.SpellMode is { HasRemoval: true }
                && (Driver is not TableGame.Seat seat || TableCounterspell.IsCounter(card)
                    || TableRemoval.Find(seat.Game, seat, card).Controller is not null);
        }

        // Combat buffs prefer an attacker. A defender remains a legal fallback and can deal noncombat damage.
        bool combatBuff = card.SpellMode.Action is GoldfishSpellAction.AddCountersAndEvade or GoldfishSpellAction.GrantDoubleStrike;
        target = Board.Where(piece => CanTargetAlly(card, piece))
            .OrderByDescending(piece => combatBuff ? CanDeclareAttacker(piece) : Ready(piece) && !piece.Tapped)
            .ThenByDescending(piece => GoldfishEffects.Power(this, piece)).FirstOrDefault();
        return target is not null;
    }

    internal Permanent? LowestValueCreature(HashSet<Permanent>? sacrificed = null, IReadOnlyList<Permanent>? protectedPieces = null) =>
        Board.Where(piece => piece.Creature && !piece.Removed && sacrificed?.Contains(piece) != true
                && protectedPieces?.Contains(piece) != true)
            .MinBy(piece => piece.Card.ManaValue);

    private static bool CanTargetAlly(GoldfishCard card, Permanent target) =>
        target.Creature && !target.Removed && GoldfishCounterEngineCards.CanTargetFromHand(card, target, opposing: false);

    internal bool LegalSpellChoice(GoldfishCard spell, Permanent target) =>
        spell.SpellMode is { SacrificeCreature: true }
            ? target.Creature && !target.Removed && Board.Contains(target)
            : LegalSpellTarget(spell, target);

    internal bool LegalSpellTarget(GoldfishCard card, Permanent? target) =>
        card.SpellMode switch
        {
            { Action: GoldfishSpellAction.Hold } => false,
            { Action: GoldfishSpellAction.DoubleAndHalveLife } mode =>
                mode.Opponent is int opponent ? CanTargetOpponent(opponent) : HighestLifeOpponent() is not null,
            { Action: GoldfishSpellAction.DamageAndGainLife } => target is not null && DamageRecipient(card, target) is not null,
            { Action: GoldfishSpellAction.Draw } => Driver is not TableGame.Seat seat || seat.Game.CanTargetPlayer(seat, seat),
            { RequiresCreature: true } => target is not null && Board.Contains(target) && CanTargetAlly(card, target),
            _ => true,
        };

    internal void ResolveSpellMode(GoldfishCard spell, Permanent? target)
    {
        if (spell.SpellMode is not { } mode || !LegalSpellTarget(spell, target))
        {
            return;
        }
        switch (mode.Action)
        {
            case GoldfishSpellAction.GrantDeathReturn:
                Driver.ChangeLife(-mode.Amount, checkForLoss: true);
                var recipientCreature = target!;
                recipientCreature.ReturnTappedCount = recipientCreature.ReturnTappedTurn == Driver.Turn
                    ? recipientCreature.ReturnTappedCount + 1 : 1;
                recipientCreature.ReturnTappedTurn = Driver.Turn;
                break;
            case GoldfishSpellAction.DoubleAndHalveLife:
                if ((mode.Opponent ?? HighestLifeOpponent()) is int opponent)
                {
                    ResolveLifeTotals(opponent);
                }
                break;
            case GoldfishSpellAction.DamageAndGainLife:
                if (mode.Amount > 0 && target is not null && DamageRecipient(spell, target) is { } recipient)
                {
                    DealDamageAndGainLife(recipient, target, mode.Amount);
                }
                break;
            case GoldfishSpellAction.Draw:
                Draw(mode.Amount);
                break;
            case GoldfishSpellAction.GainLife:
                GainLife(mode.Amount);
                break;
            case GoldfishSpellAction.AddCountersAndEvade:
                GoldfishEffects.AddPowerCounters(this, target!, mode.Amount);
                target!.TemporaryUnblockable = true;
                break;
            case GoldfishSpellAction.GrantDoubleStrike:
                target!.TemporaryDoubleStrike = true;
                target.TemporaryTrample |= Board.Any(piece => piece.Creature && !piece.Removed
                    && GoldfishEffects.Power(this, piece) >= mode.Amount);
                break;
            case GoldfishSpellAction.DamageOthersByPower:
                TableCombat.DealDamageByPower(this, target!);
                break;
        }
    }
}
