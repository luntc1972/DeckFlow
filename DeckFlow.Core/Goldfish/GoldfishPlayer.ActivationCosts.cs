using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal bool PayActivatedEffect(Permanent source, Effect effect, Cost cost, Cost? reserve,
        bool spend, int effectLife = 0)
    {
        if (source.Removed || !source.IsActive(effect) || source.ForeshadowCounters < effect.ActivationForeshadowCost
            || (effect.Kind == EffectKind.Harness && source.Harnessed)
            || (effect.ActivationTaps && (source.Tapped || !Ready(source))))
        {
            return false;
        }

        // The loss follows the draw, so hold life for it during both preview and payment.
        // An immediate win preempts state-based losses, never the actual activation costs.
        if (effect.Kind == EffectKind.Draw)
        {
            effectLife = effect.WinsByDrawing(_remaining) ? 0 : effect.DrawLifeLoss;
        }

        int needed = effect.PrintedActivation?.CreatureCounters ?? 0;
        GoldfishMana.ReservedPermanents reserved = effect.ActivationTaps ? new(source) : default;
        Permanent? exile = null;
        if (effect.ActivationExilesCreature)
        {
            // Preserve the object through payment. It can still use a tap-only mana ability.
            exile = Board.Find(p => p.Creature && !p.Removed && p != source && !IsCommander(p.Id));
            if (exile is null)
            {
                return false;
            }
            reserved = reserved with { KeepInPlay = exile, LeavesAfterPayment = true };
        }
        Permanent? land = null;
        if (effect.PrintedActivation?.SacrificeLandAtLife is int threshold)
        {
            // Only the choice policy prefers tapped lands. The printed cost is a land sacrifice.
            if (_lastLandForLifeTurn == Driver.Turn || (Driver.Life > threshold && !CanDrawFromLifeGain(effect.Amount)))
            {
                return false;
            }
            land = Board.Find(piece => piece.Land && piece.Tapped && !piece.Removed);
            if (land is null)
            {
                return false;
            }
            reserved = new(land);
        }
        List<CounterPayment>? payments = null;
        if (needed > 0)
        {
            payments = PlanCounterCost(needed);
            if (payments is null)
            {
                return false;
            }
            foreach (var payment in payments)
            {
                // A mana ability must not spend the same counters or sacrifice the donor.
                // At most three donors are allowed, with no simultaneous source tap cost.
                if (ConsumesManaSource(payment.Donor))
                {
                    reserved = new(payment.Donor, reserved.Source, reserved.Helper);
                }
            }
        }

        // Vanishing can trigger during payment, but no donor may be sacrificed until the full cost is paid.
        using var paymentScope = spend && payments is not null ? _triggers?.DeferUntilRuleCompletes() : null;
        if (!Mana.Pay(cost, spend: spend, reserve: reserve, reserved: reserved, effectLife: effectLife))
        {
            return false;
        }
        if (!spend)
        {
            return true;
        }

        source.ForeshadowCounters -= effect.ActivationForeshadowCost;
        if (effect.ActivationTaps)
        {
            Tap(source);
        }
        if (exile is not null)
        {
            RemoveFromBoard(exile);
        }
        if (payments is not null)
        {
            foreach (var payment in payments)
            {
                payment.Spend(this);
            }
            List<Permanent>? dying = null;
            foreach (var payment in payments)
            {
                var donor = payment.Donor;
                if ((donor.Creature && GoldfishEffects.Toughness(this, donor) <= 0)
                    || (donor.Card.IsPlaneswalker && !donor.AnimatedByCounterEquipment && donor.LoyaltyCounters <= 0))
                {
                    (dying ??= []).Add(donor);
                }
            }
            if (dying is not null)
            {
                // Costs are complete. These creatures die together before the next priority window.
                RemoveCreatures(dying);
            }
        }
        if (land is not null)
        {
            _lastLandForLifeTurn = Driver.Turn;
            Remove(land);
        }
        if (effect.PrintedActivation?.SacrificeSelf == true)
        {
            Remove(source);
        }
        return true;
    }

    private static bool ConsumesManaSource(Permanent donor) =>
        donor.Card.ChargeMana || donor.Card.SacrificeMana.Amount > 0 || donor.ResourceToken == GoldfishTokenType.Treasure;

    private readonly record struct CounterPayment(Permanent Donor, int Power, int Foreshadow, int Loyalty, int Lore, int Charge, int Time = 0)
    {
        internal int Count => Math.Abs(Power) + Foreshadow + Loyalty + Lore + Charge + Time;

        internal void Spend(GoldfishPlayer player)
        {
            Donor.PowerCounters -= Power;
            Donor.Power -= Power;
            Donor.ForeshadowCounters -= Foreshadow;
            Donor.LoyaltyCounters -= Loyalty;
            Donor.LoreCounters -= Lore;
            if (Charge != 0)
            {
                // Losing a charge counter can stop a Spacecraft from being a creature.
                Donor.Charge -= Charge;
            }
            if (Time > 0)
            {
                Donor.TimeCounters -= Time;
                if (Donor.TimeCounters == 0)
                {
                    player.FireSourceEvent(Donor, GoldfishCard.Trigger.LastTimeCounterRemoved);
                }
            }
        }
    }

    private List<CounterPayment>? PlanCounterCost(int needed)
    {
        List<CounterPayment>? plan = null;
        // Remove -1/-1 counters first, then spend spare counters across the board. Only break a
        // station threshold or risk a creature's death if the harmless payments are insufficient.
        bool payable = Gather(negativeOnly: true) || Gather() || Gather(reserveDonors: true)
            || Gather(preserve: false) || Gather(reserveDonors: true, preserve: false);
        return payable ? plan : null;

        bool Gather(bool negativeOnly = false, bool reserveDonors = false, bool preserve = true)
        {
            foreach (var donor in Board)
            {
                if (donor.Removed || !donor.Creature || donor.CounterCount == 0
                    || ConsumesManaSource(donor) != reserveDonors || (negativeOnly && donor.PowerCounters >= 0))
                {
                    continue;
                }

                plan ??= new(needed);
                int index = 0;
                while (index < plan.Count && plan[index].Donor != donor)
                {
                    index++;
                }
                int prior = index < plan.Count ? plan[index].Count : 0;
                var payment = negativeOnly
                    ? new CounterPayment(donor, Math.Max(-needed, donor.PowerCounters), 0, 0, 0, 0)
                    : ChooseCounters(donor, prior + needed, preserve);
                if (payment.Count <= prior)
                {
                    continue;
                }
                if (index < plan.Count)
                {
                    plan[index] = payment;
                }
                else
                {
                    plan.Add(payment);
                }
                needed -= payment.Count - prior;
                if (needed == 0)
                {
                    return true;
                }
            }
            return false;
        }
    }

    private CounterPayment ChooseCounters(Permanent donor, int needed, bool preserve)
    {
        // Net negative power counters are -1/-1 counters. Spending one restores a point of power.
        int power = Math.Clamp(donor.PowerCounters, -needed, 0);
        needed += power;
        int bonuses = donor.CounterEquipmentCount;
        // A +1/+1 counter also contributes to the bonus from counter-based equipment.
        int room = Math.Max(0, GoldfishEffects.Toughness(this, donor) - 1);
        int keepLoyalty = preserve && donor.Planeswalker ? 1 : 0;
        int keepCharge = preserve ? donor.Card.Station?.CreatureTier ?? 0 : 0;
        int foreshadow = Take(donor.ForeshadowCounters, bonuses);
        int loyalty = Take(donor.LoyaltyCounters - keepLoyalty, bonuses);
        int lore = Take(donor.LoreCounters, bonuses);
        int charge = Take(donor.Charge - keepCharge, bonuses);
        int time = Take(donor.TimeCounters - (preserve ? 1 : 0), bonuses);
        power += Take(donor.PowerCounters, bonuses + 1);
        return new(donor, power, foreshadow, loyalty, lore, charge, time);

        int Take(int available, int toughnessLoss)
        {
            int amount = Math.Clamp(available, 0, needed);
            if (preserve && toughnessLoss > 0)
            {
                amount = Math.Min(amount, room / toughnessLoss);
                room -= amount * toughnessLoss;
            }
            needed -= amount;
            return amount;
        }
    }
}
