using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal sealed partial class Permanent
    {
        internal bool HasSelfHexproof
        {
            get
            {
                foreach (var effect in Card.Effects)
                {
                    if (effect.Kind == EffectKind.SelfHexproof && IsActive(effect))
                    {
                        return true;
                    }
                }
                return false;
            }
        }
    }

    // The pilot chooses opposing permanents it expects to remove. Indestructible
    // and toughness influence the choice but cannot make a locked target illegal.
    internal Permanent? ChoosePermanentTarget(Effect effect)
    {
        if (Driver is not TableGame.Seat seat)
        {
            return null;
        }

        var removal = new TableRemoval.Interaction(TableRemoval.Kind.Targeted, effect.OptionalTarget);
        Permanent? best = null;
        foreach (var rival in seat.Game.Seats)
        {
            if (rival == seat || rival.Loss is not null)
            {
                continue;
            }
            foreach (var item in rival.Player.Board)
            {
                if (item.Removed || !removal.Matches(rival, item, seat)
                    || (best is not null && item.Card.ManaValue <= best.Card.ManaValue))
                {
                    continue;
                }

                bool walker = item.Card.IsPlaneswalker && !item.AnimatedByCounterEquipment;
                if (effect.Kind == EffectKind.DamagePermanent && walker && item.LoyaltyCounters <= effect.Amount)
                {
                    best = item;
                }
                else if (!TableProtection.IsIndestructible(rival.Player, item)
                    && (effect.Kind == EffectKind.DestroyPermanents
                        || item.Creature && GoldfishEffects.Toughness(rival.Player, item) <= effect.Amount))
                {
                    best = item;
                }
            }
        }
        return best;
    }

    internal TableRemoval.Target? LegalPermanentTarget(Effect effect, Permanent target)
    {
        if (Driver is TableGame.Seat seat && !target.Removed)
        {
            var removal = new TableRemoval.Interaction(TableRemoval.Kind.Targeted, effect.OptionalTarget);
            foreach (var rival in seat.Game.Seats)
            {
                var chosen = new TableRemoval.Target(rival, target, removal, seat);
                if (rival != seat && chosen.LegalPermanentTarget)
                {
                    return chosen;
                }
            }
        }
        return null;
    }

    internal void DestroyTappedCreatures()
    {
        if (Driver is TableGame.Seat seat)
        {
            using var deferred = _triggers!.DeferUntilRuleCompletes();
            foreach (var owner in seat.Game.Seats)
            {
                if (owner.Loss is null)
                {
                    Sweep(owner.Player);
                }
            }
        }
        else
        {
            Sweep(this);
        }

        static void Sweep(GoldfishPlayer owner)
        {
            var dying = owner.Board.Where(p => p.Creature && p.Tapped && !TableProtection.IsIndestructible(owner, p)).ToArray();
            if (dying.Length > 0)
            {
                owner.RemoveCreatures(dying);
            }
        }
    }

    internal void ExchangeHand()
    {
        if (Hand.Count == 0 || Hand.Count > _remaining || Hand.Exists(Policy.IsPiece))
        {
            return;
        }

        using var deferred = _triggers!.DeferUntilRuleCompletes();
        int discarded = RemoveDiscardedCards(Hand.Count);
        Driver.CardsDiscarded(this, discarded);
        if (!Driver.Finished)
        {
            Draw(discarded);
        }
    }

    internal void DamageOtherOpponents(Permanent source, int amount, int defender)
    {
        if (amount <= 0)
        {
            return;
        }
        if (Driver is TableGame.Seat seat)
        {
            TableCombat.DamageOtherOpponents(seat, source, amount, defender);
        }
        else if (Driver is GoldfishGame solo && (uint)defender < (uint)solo.Rivals.Length)
        {
            for (int i = 0; i < solo.Rivals.Length; i++)
            {
                if (i != defender && solo.Rivals[i].Alive)
                {
                    solo.Rivals[i].Life -= amount;
                }
            }
        }
    }
}
