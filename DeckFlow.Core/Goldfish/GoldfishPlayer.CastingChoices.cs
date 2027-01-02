using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    // Keep the chosen face, opponent and X on the announced spell and on copies of that spell.
    internal GoldfishCard AnnounceCast(GoldfishCard spell, bool free = false,
        GoldfishCard.Cost? reserve = null, ReadOnlySpan<int> unavailable = default)
    {
        if (spell.SpellMode is { Action: GoldfishSpellAction.DoubleAndHalveLife } half)
        {
            return spell with
            {
                ManaValue = spell.CastingCost.Generic + spell.CastingCost.Symbols.Count,
                SpellMode = half with { Opponent = half.Opponent ?? HighestLifeOpponent() },
            };
        }
        if (spell.SpellMode is { Action: GoldfishSpellAction.DamageAndGainLife } damage)
        {
            int x = free ? 0 : damage.Amount;
            return spell with { ManaValue = spell.ManaValue + x, SpellMode = damage with { Amount = x } };
        }
        return AnnounceSearch(spell, free, reserve, unavailable);
    }

    private int? HighestLifeOpponent()
    {
        if (Driver is TableGame.Seat caster)
        {
            return caster.Game.Seats.Where(v => v != caster && caster.Game.CanTargetPlayer(caster, v))
                .MaxBy(v => v.Life)?.Position;
        }
        if (Driver is GoldfishGame solo)
        {
            return Enumerable.Range(0, solo.Rivals.Length).Where(i => solo.Rivals[i].Alive)
                .OrderByDescending(i => solo.Rivals[i].Life).Cast<int?>().FirstOrDefault();
        }
        return null;
    }

    private bool CanTargetOpponent(int index) => Driver switch
    {
        TableGame.Seat caster => index != caster.Position && caster.Game.CanTargetPlayer(caster, caster.Game.Seats[index]),
        GoldfishGame solo => solo.Rivals[index].Alive,
        _ => false,
    };

    private void ResolveLifeTotals(int opponent)
    {
        using var delayed = _triggers?.DeferUntilRuleCompletes();
        GainLife((int)Driver.Life);
        if (Driver is TableGame.Seat seat)
        {
            Driver.DrainOpponents(true, (int)Math.Ceiling(seat.Game.Seats[opponent].Life / 2), opponent);
        }
        else if (Driver is GoldfishGame solo)
        {
            solo.DrainRivals(true, (int)Math.Ceiling(solo.Rivals[opponent].Life / 2), opponent);
        }
    }

    private static readonly TableRemoval.Interaction DamageTarget = new(TableRemoval.Kind.Targeted,
        TableRemoval.Victims.Creature | TableRemoval.Victims.Planeswalker);

    private Permanent? ChooseDamageRecipient(GoldfishCard spell, int amount)
    {
        if (Driver is not TableGame.Seat caster)
        {
            return null;
        }
        Permanent? best = null;
        bool lethal = false;
        foreach (var owner in caster.Game.Seats)
        {
            if (owner == caster || owner.Loss is not null)
            {
                continue;
            }
            foreach (var piece in owner.Player.Board)
            {
                if (piece.Removed || !DamageTarget.Matches(owner, piece, caster)
                    || !GoldfishCounterEngineCards.CanTargetFromHand(spell, piece, opposing: true))
                {
                    continue;
                }
                int marked = owner.Game.StackPilot?.MarkedDamage(piece) ?? piece.LegacyDamage;
                bool kills = piece.Creature && TableCombat.HasLethalDamage(owner.Player, piece, marked + amount)
                    || piece.Card.IsPlaneswalker && !piece.AnimatedByCounterEquipment && piece.LoyaltyCounters <= amount;
                if (best is null || (kills && !lethal) || (kills == lethal && piece.Card.ManaValue > best.Card.ManaValue))
                {
                    best = piece;
                    lethal = kills;
                }
            }
        }
        return best;
    }

    private TableGame.Seat? DamageRecipient(GoldfishCard spell, Permanent victim)
    {
        if (Driver is not TableGame.Seat caster || victim.Removed
            || !GoldfishCounterEngineCards.CanTargetFromHand(spell, victim, opposing: true))
        {
            return null;
        }
        return caster.Game.Seats.FirstOrDefault(owner => owner != caster && owner.Loss is null
            && owner.Player.Board.Contains(victim) && DamageTarget.Matches(owner, victim, caster));
    }

    private void DealDamageAndGainLife(TableGame.Seat owner, Permanent victim, int amount)
    {
        using var delayed = _triggers?.DeferUntilRuleCompletes();
        var stack = owner.Game.StackPilot;
        bool walker = victim.Card.IsPlaneswalker && !victim.AnimatedByCounterEquipment;
        if (walker)
        {
            victim.LoyaltyCounters = Math.Max(0, victim.LoyaltyCounters - amount);
        }
        bool lethal = false;
        if (victim.Creature)
        {
            if (stack is null)
            {
                victim.LegacyDamage += amount;
                lethal = TableCombat.HasLethalDamage(owner.Player, victim, victim.LegacyDamage);
            }
            else
            {
                stack.MarkDamage(victim, amount);
            }
        }
        GainLife(amount);
        if (!victim.Removed && (lethal || (walker && victim.LoyaltyCounters == 0)))
        {
            owner.Player.Remove(victim);
        }
    }
}
