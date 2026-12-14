using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>Unspent sources and floating mana for a single turn.</summary>
internal sealed class AgentGoldfishManaPool
{
    private readonly List<ManaColor[][]> sources;

    internal AgentGoldfishManaPool() : this([])
    {
    }

    private AgentGoldfishManaPool(List<ManaColor[][]> sources)
    {
        this.sources = sources;
    }

    internal int Available => sources.Sum(options => options.Max(option => option.Length));

    internal void Add(ManaColor[][] options)
    {
        if (options.Length > 0 && options[0].Length > 0)
        {
            sources.Add(options);
        }
    }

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

    private void PayGeneric(int generic)
    {
        for (int source = 0; generic > 0 && source < sources.Count; source++)
        {
            ManaColor[] option = sources[source].MaxBy(choice => choice.Length)!;
            int spend = Math.Min(generic, option.Length);
            if (spend > 0)
            {
                sources[source] = [option[spend..]];
                generic -= spend;
            }
        }

        sources.RemoveAll(options => options[0].Length == 0);
    }

    private static ManaColor[] SpendOne(ManaColor[] option, int matching) =>
        [.. option.AsSpan(0, matching), .. option.AsSpan(matching + 1)];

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
