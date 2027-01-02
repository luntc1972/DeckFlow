namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal bool TrySelectSpellTarget(GoldfishCard card, out Permanent? target)
    {
        target = null;
        if (card.SpellMode is not { RequiresCreature: true })
        {
            return LegalSpellTarget(card, null) || card.SpellMode is { HasRemoval: true }
                && (Driver is not TableGame.Seat seat || TableCounterspell.IsCounter(card)
                    || TableRemoval.Find(seat.Game, seat, card).Controller is not null);
        }

        target = Board.Where(piece => CanTargetAlly(card, piece))
            .OrderByDescending(piece => Ready(piece) && !piece.Tapped)
            .ThenByDescending(piece => GoldfishEffects.Power(this, piece)).FirstOrDefault();
        return target is not null;
    }

    private static bool CanTargetAlly(GoldfishCard card, Permanent target) =>
        target.Creature && !target.Removed && GoldfishCounterEngineCards.CanTargetFromHand(card, target, opposing: false);

    internal bool LegalSpellTarget(GoldfishCard card, Permanent? target) =>
        card.SpellMode switch
        {
            { Action: GoldfishSpellAction.Hold } => false,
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
