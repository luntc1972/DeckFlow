using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishMana
{
    private const int LifePaymentLimit = 64;

    // Keep the normal cost legal. Prefer conserving mana above four life and spend the last
    // few points only when mana alone will not work. Every candidate goes through the same
    // payment solver, including damage, reserves, conditional colors and untapped sources.
    private List<Cost>? LifePaymentChoices(Cost cost, int life, GoldfishPlayer.Permanent? sacrifice = null,
        GoldfishPlayer.Permanent? exile = null)
    {
        if (!player.HasLifePayments || !cost.IsPayable || cost.Symbols.Count == 0 || cost.Life >= life
            || player.Driver is TableGame.Seat { ProtectedUntilUntap: true })
        {
            return null;
        }

        Span<int> prices = stackalloc int[(int)ManaColor.Green + 1];
        prices.Clear();
        foreach (var source in player.Board)
        {
            if (source.Removed || source.Land || source == sacrifice || source == exile)
            {
                continue;
            }
            foreach (var grant in source.Card.Effects)
            {
                if (grant.Kind != EffectKind.LifeForMana || !source.IsActive(grant))
                {
                    continue;
                }
                int color = (int)grant.LifePaymentColor;
                if (prices[color] == 0 || prices[color] > grant.Amount)
                {
                    prices[color] = grant.Amount;
                }
            }
        }

        // Group interchangeable pips. Bound exploration when several distinct grants coexist.
        List<Cost>? choices = null;
        for (int color = 1; color < prices.Length; color <<= 1)
        {
            int price = prices[color];
            if (price <= 0)
            {
                continue;
            }
            var pip = new Symbol((ManaColor)color);
            int matching = cost.Symbols.Count(symbol => symbol == pip);
            if (matching == 0)
            {
                continue;
            }
            choices ??= [cost];
            int prior = choices.Count;
            for (int choice = 0; choice < prior && choices.Count < LifePaymentLimit; choice++)
            {
                var basis = choices[choice];
                int max = Math.Min(matching, (life - basis.Life) / price);
                for (int count = max; count > 0 && choices.Count < LifePaymentLimit; count--)
                {
                    int remaining = count;
                    var symbols = basis.Symbols.Where(symbol => symbol != pip || remaining-- <= 0).ToArray();
                    choices.Add(basis with { Symbols = symbols, Life = basis.Life + price * count });
                }
            }
        }
        if (choices is null || choices.Count < 2)
        {
            return null;
        }
        return choices.OrderBy(candidate => candidate.Life <= life - 4 ? -candidate.Life : candidate.Life).ToList();
    }
}
