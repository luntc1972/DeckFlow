using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal bool HasLifePayments => _models.HasLifePayments;

    // Select the optional cost before committing any part of the payment. Applying reductions
    // once to the total cost also preserves reductions that exceed the base generic amount.
    internal bool PayCastCost(int id, ref GoldfishCard spell, Permanent? target, Cost cost, int tax,
        bool spend = true, Cost? reserve = null, ReadOnlySpan<int> unavailable = default, int effectLife = 0,
        bool convoke = false, bool persistentReserve = true)
    {
        if (spend && spell.OffspringCost is { } extra)
        {
            Cost combined = CostToPay(id, out int totalTax, out _, additionalCost: extra);
            if (Mana.PayForSpell(spell, target, combined, totalTax, reserve: reserve, unavailable: unavailable,
                effectLife: effectLife, convoke: convoke, persistentReserve: persistentReserve))
            {
                spell = spell with { OffspringPaid = true };
                return true;
            }
        }
        return Mana.PayForSpell(spell, target, cost, tax, spend, reserve, unavailable, effectLife, convoke, persistentReserve);
    }

    internal void CreateOffspring(Permanent source)
    {
        // Copy the printed abilities and replace only the token's base stats. It was never cast.
        var card = source.Card with { Power = 1, Toughness = 1, OffspringPaid = false };
        var token = new Permanent(card, -1, Driver.Turn, false, false, 1);
        GoldfishStation.AddEntryCharge(this, token);
        Board.Add(token);
        ResolveCreatureCopy(token, deferTokenBatch: false);
    }
}
