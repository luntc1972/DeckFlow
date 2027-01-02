using System.Numerics;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Assigns mana sources to costs while respecting color requirements.</summary>
internal static class ManaPayment
{
    [Flags]
    private enum Payments { None = 0, First = 1, Reserve = 2, Both = First | Reserve }

    // Instant and sorcery spells also qualify for noncreature-only mana. The two
    // restrictions are nested, so at most one side can have exclusive access.
    private readonly record struct Eligibility(Payments Noncreature, Payments InstantOrSorcery)
    {
        internal static Eligibility For(Cost first, Cost? reserve = null)
        {
            reserve ??= first;
            return new(Allowed(first.NoncreatureSpellSlot != 0 || first.InstantOrSorcerySpell,
                    reserve.NoncreatureSpellSlot != 0 || reserve.InstantOrSorcerySpell),
                Allowed(first.InstantOrSorcerySpell, reserve.InstantOrSorcerySpell));

            static Payments Allowed(bool first, bool second) =>
                (first ? Payments.First : Payments.None) | (second ? Payments.Reserve : Payments.None);
        }

        internal Payments ForSource(Mana mana) => mana.InstantOrSorceryOnly ? InstantOrSorcery
            : mana.NoncreatureSpellOnly ? Noncreature : Payments.Both;

        internal Payments Exclusive => Noncreature is Payments.First or Payments.Reserve
            ? Noncreature : InstantOrSorcery;
    }

    internal const int StackSourceLimit = 128;

    /// <summary>Attempts to pay a cost and records how much each source contributes.</summary>
    internal static bool TryPay(ReadOnlySpan<Mana> sources, Cost cost, Span<int> spent, int life, int extraGeneric = 0,
        Span<int> symbolSources = default)
    {
        if (!cost.IsPayable || (cost.Life > 0 && cost.Life > life))
        {
            return false;
        }

        long generic = (long)cost.Generic + extraGeneric;
        var eligible = Eligibility.For(cost);
        long available = AvailableUnits(sources, eligible);

        spent.Clear();
        // Two-brid symbols paid as generic have no required source.
        symbolSources.Fill(-1);
        return Match(sources, cost.Symbols, spent, 0, generic, available, eligible, symbolSources: symbolSources);
    }

    /// <summary>Checks payment while preserving enough mana for a second cost.</summary>
    internal static bool TryPayWithReserve(ReadOnlySpan<Mana> sources, Cost cost, Cost reserve, Span<int> spent, int life, int tax)
    {
        if (!cost.IsPayable || !reserve.IsPayable || cost.Life + reserve.Life > life)
        {
            return false;
        }

        Symbol[] symbols = [.. cost.Symbols, .. reserve.Symbols];
        Span<int> joint = sources.Length <= StackSourceLimit ? stackalloc int[sources.Length] : new int[sources.Length];
        joint.Clear();
        spent.Clear();
        var eligible = Eligibility.For(cost, reserve);
        long available = AvailableUnits(sources, eligible);

        long generic = (long)cost.Generic + tax;
        return Match(sources, symbols, joint, 0, generic + reserve.Generic, available, eligible, cost.Symbols.Count, spent, generic);
    }

    /// <summary>Counts the mana units still available for assignment.</summary>
    private static long AvailableUnits(ReadOnlySpan<Mana> sources, Eligibility eligible)
    {
        long available = 0;
        foreach (Mana source in sources)
        {
            if (source.Colors != ManaColor.None && source.Amount > 0
                && eligible.ForSource(source) != Payments.None)
            {
                available += source.Amount;
            }
        }

        return available;
    }

    /// <summary>Matches a mana requirement to an eligible source.</summary>
    private static bool Match(
        ReadOnlySpan<Mana> sources, IReadOnlyList<Symbol> symbols, Span<int> spent,
        int index, long generic, long available, Eligibility eligible,
        int firstCount = -1, Span<int> firstSpent = default, long firstGeneric = 0,
        Span<int> symbolSources = default)
    {
        if (available < generic + symbols.Count - index)
        {
            return false;
        }

        if (index == symbols.Count)
        {
            var exclusive = eligible.Exclusive;
            if (generic > 0 && exclusive is Payments.First or Payments.Reserve)
            {
                // Only one payment qualifies. Keep ordinary mana for the other side.
                long permitted = exclusive == Payments.First ? firstGeneric : generic - firstGeneric;
                long ordinary = available;
                for (int i = 0; i < sources.Length; i++)
                {
                    if (eligible.ForSource(sources[i]) == exclusive)
                    {
                        ordinary -= sources[i].Amount - spent[i];
                    }
                }
                if (generic - permitted > ordinary)
                {
                    return false;
                }
                for (int i = 0; i < sources.Length && permitted > 0; i++)
                {
                    if (eligible.ForSource(sources[i]) == exclusive)
                    {
                        int used = (int)Math.Min(permitted, sources[i].Amount - spent[i]);
                        if (exclusive == Payments.First)
                        {
                            firstSpent[i] += used;
                            firstGeneric -= used;
                        }
                        spent[i] += used;
                        permitted -= used;
                        generic -= used;
                    }
                }
            }

            // A final pass keeps sources with a more valuable alternative available for a reserve.
            const int Deferred = 7;
            for (int priority = 1; priority <= Deferred && generic > 0; priority++)
            {
                for (int i = 0; i < sources.Length && generic > 0; i++)
                {
                    if (eligible.ForSource(sources[i]) != Payments.Both)
                    {
                        continue;
                    }
                    if ((sources[i].SpendLastForGeneric ? Deferred : Flexibility(sources[i])) == priority)
                    {
                        int used = (int)Math.Min(generic, Math.Max(0, sources[i].Amount - spent[i]));
                        if (firstGeneric > 0)
                        {
                            int paid = (int)Math.Min(firstGeneric, used);
                            firstSpent[i] += paid;
                            firstGeneric -= paid;
                        }
                        spent[i] += used;
                        generic -= used;
                    }
                }
            }

            return generic == 0;
        }

        Symbol symbol = symbols[index];
        // Colors are interchangeable only within the same spending restriction.
        var side = firstCount < 0 || index < firstCount ? Payments.First : Payments.Reserve;
        ulong ordinaryTried = 0;
        ulong restrictedTried = 0;
        for (int flexibility = 1; flexibility <= 6; flexibility++)
        {
            for (int i = 0; i < sources.Length; i++)
            {
                Mana source = sources[i];
                var allowed = eligible.ForSource(source);
                bool restricted = allowed != Payments.Both;
                if ((allowed & side) == 0)
                {
                    continue;
                }
                ref ulong tried = ref (restricted ? ref restrictedTried : ref ordinaryTried);
                ulong bit = 1UL << (int)source.Colors;
                if (spent[i] >= source.Amount || (source.Colors & symbol.Colors) == 0
                    || (tried & bit) != 0 || Flexibility(source) != flexibility)
                {
                    continue;
                }

                tried |= bit;
                spent[i]++;
                if (Match(sources, symbols, spent, index + 1, generic, available - 1, eligible, firstCount, firstSpent, firstGeneric, symbolSources))
                {
                    if (!symbolSources.IsEmpty)
                    {
                        symbolSources[index] = i;
                    }
                    if (index < firstCount)
                    {
                        firstSpent[i]++;
                    }
                    return true;
                }

                spent[i]--;
            }
        }

        return symbol.GenericAlternative > 0
            && Match(sources, symbols, spent, index + 1, generic + symbol.GenericAlternative, available, eligible, firstCount, firstSpent,
                firstGeneric + (index < firstCount ? symbol.GenericAlternative : 0), symbolSources);
    }

    /// <summary>Ranks mana options by how many requirements they can cover.</summary>
    // Use fixed single-color sources first, but preserve more flexible sources such as Treasure.
    private static int Flexibility(Mana source) =>
        source.OneColorOutput ? 2 : BitOperations.PopCount((uint)source.Colors);
}
