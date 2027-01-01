namespace DeckFlow.Core.Goldfish;

/// <summary>An empty input set adds the output once per batch. Otherwise each matching resource is replaced.</summary>
internal sealed record GoldfishTokenReplacement(int Inputs, int Outputs, int Order)
{
    internal static int Bit(GoldfishTokenType type) => 1 << (int)type;
    internal bool Batch => Inputs == 0;

    internal void Apply(Span<int> counts)
    {
        int quantity = Batch ? 1 : 0;
        if (!Batch)
        {
            for (int i = 0; i < counts.Length; i++)
            {
                if ((Inputs & (1 << i)) != 0)
                {
                    quantity = checked(quantity + counts[i]);
                    counts[i] = 0;
                }
            }
        }

        for (int i = 0; i < counts.Length; i++)
        {
            if ((Outputs & (1 << i)) != 0)
            {
                counts[i] = checked(counts[i] + quantity);
            }
        }
    }
}

/// <summary>One branch of an ordered resource-token preference.</summary>
internal sealed record GoldfishResourceChoice(GoldfishTokenType Token, int MinMana = 0, int? MaxLife = null, bool EmptyHand = false)
{
    internal bool Unconditional => MinMana == 0 && MaxLife is null && !EmptyHand;
}
