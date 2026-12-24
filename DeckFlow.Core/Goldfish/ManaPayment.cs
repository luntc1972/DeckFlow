using System.Numerics;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal static class ManaPayment
{
    // Each result element is the number of units spent from the corresponding source.
    internal static int[]? Pay(ReadOnlySpan<Mana> sources, Cost cost, int life = 0, int extraGeneric = 0)
    {
        Span<int> spent = sources.Length <= 128 ? stackalloc int[sources.Length] : new int[sources.Length];
        return TryPay(sources, cost, spent, life, extraGeneric) ? spent.ToArray() : null;
    }

    internal static bool TryPay(ReadOnlySpan<Mana> sources, Cost cost, Span<int> spent, int life, int extraGeneric = 0)
    {
        if (!cost.IsPayable || (cost.Life > 0 && cost.Life > life))
        {
            return false;
        }

        long generic = (long)cost.Generic + extraGeneric;
        long available = 0;
        foreach (Mana source in sources)
        {
            if (source.Colors != ManaColor.None && source.Amount > 0)
            {
                available += source.Amount;
            }
        }

        spent.Clear();
        return Match(sources, cost.Symbols, spent, 0, generic, available);
    }

    private static bool Match(
        ReadOnlySpan<Mana> sources, IReadOnlyList<Symbol> symbols, Span<int> spent,
        int index, long generic, long available)
    {
        if (available < generic + symbols.Count - index)
        {
            return false;
        }

        if (index == symbols.Count)
        {
            for (int flexibility = 1; flexibility <= 6 && generic > 0; flexibility++)
            {
                for (int i = 0; i < sources.Length && generic > 0; i++)
                {
                    if (Flexibility(sources[i]) == flexibility)
                    {
                        int used = (int)Math.Min(generic, Math.Max(0, sources[i].Amount - spent[i]));
                        spent[i] += used;
                        generic -= used;
                    }
                }
            }

            return generic == 0;
        }

        Symbol symbol = symbols[index];
        // Sources with the same mask are interchangeable for feasibility, even with different capacities.
        ulong tried = 0;
        for (int flexibility = 1; flexibility <= 6; flexibility++)
        {
            for (int i = 0; i < sources.Length; i++)
            {
                Mana source = sources[i];
                ulong bit = 1UL << (int)source.Colors;
                if (spent[i] >= source.Amount || (source.Colors & symbol.Colors) == 0
                    || (tried & bit) != 0 || Flexibility(source) != flexibility)
                {
                    continue;
                }

                tried |= bit;
                spent[i]++;
                if (Match(sources, symbols, spent, index + 1, generic, available - 1))
                {
                    return true;
                }

                spent[i]--;
            }
        }

        return symbol.GenericAlternative > 0
            && Match(sources, symbols, spent, index + 1, generic + symbol.GenericAlternative, available);
    }

    private static int Flexibility(Mana source) => BitOperations.PopCount((uint)source.Colors);
}
