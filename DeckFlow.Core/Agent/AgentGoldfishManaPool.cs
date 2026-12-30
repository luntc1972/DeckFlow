using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>Unspent sources and floating mana for a single turn.</summary>
internal sealed class AgentGoldfishManaPool
{
    private readonly List<ManaColor[][]> sources;

    /// <summary>Tracks available mana and the options for spending each unit.</summary>
    internal AgentGoldfishManaPool() : this([])
    {
    }

    /// <summary>Initializes a pool with its available mana choices.</summary>
    private AgentGoldfishManaPool(List<ManaColor[][]> sources)
    {
        this.sources = sources;
    }

    internal int Available => sources.Sum(options => options.Max(option => option.Length));

    /// <summary>Adds the source’s spendable mana to the pool.</summary>
    internal void Add(ManaColor[][] options)
    {
        if (options.Length > 0 && options[0].Length > 0)
        {
            sources.Add(options);
        }
    }

    /// <summary>Attempts to cover the colored and generic portions of a spell cost.</summary>
    internal bool TryPay(int total, IReadOnlyList<ManaColor> pips, out AgentGoldfishManaPool remainder)
    {
        remainder = this;
        if (total == 0)
        {
            // Zero-cost effects can add mana to the returned pool during a ritual preview.
            remainder = new AgentGoldfishManaPool([.. sources]);
            return true;
        }

        if (total > Available)
        {
            return false;
        }

        var byColor = pips.GroupBy(color => color)
            .Select(group => (Color: group.Key, Needed: group.Count(),
                Available: sources.Sum(options => options.Max(option => option.Count(color => color == group.Key)))))
            .OrderBy(entry => entry.Available - entry.Needed)
            .ThenBy(entry => entry.Color)
            .ToArray();
        if (byColor.Any(entry => entry.Needed > entry.Available))
        {
            return false;
        }

        var working = new AgentGoldfishManaPool([.. sources.OrderBy(options => options.Length)]);
        ManaColor[] required = byColor.SelectMany(entry => Enumerable.Repeat(entry.Color, entry.Needed)).ToArray();
        int generic = total - required.Length;
        if (!working.PayColored(required, 0, generic))
        {
            return false;
        }

        working.PayGeneric(generic);
        remainder = working;
        return true;
    }

    /// <summary>Finds units that satisfy the required colored symbols.</summary>
    private bool PayColored(ManaColor[] required, int pip, int generic)
    {
        if (pip == required.Length)
        {
            return Available >= generic;
        }

        // Keep a source's chosen option when it floats surplus mana. Backtrack if that
        // choice would block a later colored pip, including payment with multi-mana sources.
        var tried = new List<ManaColor[][]>();
        for (int source = 0; source < sources.Count; source++)
        {
            ManaColor[][] options = sources[source];
            if (tried.Any(previous => SameOptions(previous, options)))
            {
                continue;
            }

            tried.Add(options);
            foreach (ManaColor[] option in options.OrderByDescending(option => option.Length))
            {
                int matching = Array.IndexOf(option, required[pip]);
                if (matching < 0)
                {
                    continue;
                }

                sources[source] = [SpendOne(option, matching)];
                if (PayColored(required, pip + 1, generic))
                {
                    return true;
                }

                sources[source] = options;
            }
        }

        return false;
    }

    /// <summary>Spends the remaining units on the generic portion of the cost.</summary>
    private void PayGeneric(int generic)
    {
        if (generic == 0)
        {
            sources.RemoveAll(options => options[0].Length == 0);
            return;
        }

        // Colored requirements have already been paid. Spend sources with the fewest
        // remaining color choices first, including colorless-only sources.
        int[] paymentOrder = Enumerable.Range(0, sources.Count)
            .OrderBy(source => sources[source].SelectMany(option => option)
                .Where(color => color != ManaColor.Colorless).Distinct().Count())
            .ToArray();
        foreach (int source in paymentOrder)
        {
            if (generic == 0)
            {
                break;
            }

            ManaColor[] option = sources[source].OrderByDescending(choice => choice.Length)
                .ThenByDescending(choice => choice.Count(color => color == ManaColor.Colorless))
                .First()
                .OrderBy(color => color != ManaColor.Colorless).ToArray();
            int spend = Math.Min(generic, option.Length);
            if (spend > 0)
            {
                sources[source] = [option[spend..]];
                generic -= spend;
            }
        }

        sources.RemoveAll(options => options[0].Length == 0);
    }

    /// <summary>Consumes a single unit that satisfies the payment constraint.</summary>
    private static ManaColor[] SpendOne(ManaColor[] option, int matching) =>
        [.. option.AsSpan(0, matching), .. option.AsSpan(matching + 1)];

    /// <summary>Checks whether two units have interchangeable spending options.</summary>
    private static bool SameOptions(ManaColor[][] left, ManaColor[][] right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (int option = 0; option < left.Length; option++)
        {
            if (!left[option].SequenceEqual(right[option]))
            {
                return false;
            }
        }

        return true;
    }
}
