namespace DeckFlow.Core.Manabase;

/// <summary>Reusable trial storage with independent random addresses for shuffles, activations and keeps.</summary>
internal sealed class ManabaseGoalTrialSchedule(int slotCount, int attemptCount, int seed)
{
    private readonly int[][] _permutations = Enumerable.Range(0, attemptCount).Select(_ => new int[slotCount]).ToArray();
    private readonly double[] _activation = new double[slotCount];
    private readonly double[] _keepRolls = new double[attemptCount];

    internal ReadOnlySpan<int> OrderAt(int attempt) => _permutations[attempt];

    internal double KeepRollAt(int attempt) => _keepRolls[attempt];

    internal double ActivationRollAt(int slot) => _activation[slot];

    internal void PrepareTrial(int trial)
    {
        ulong trialKey = Mix(((ulong)(uint)seed << 32) | (uint)trial);
        for (int slot = 0; slot < _activation.Length; slot++)
        {
            _activation[slot] = Unit(Mix(trialKey ^ 0xA098F2D10488B7B3UL ^ (uint)slot));
        }

        for (int attempt = 0; attempt < _permutations.Length; attempt++)
        {
            _keepRolls[attempt] = Unit(Mix(trialKey ^ 0xFBC6D8A136BE74F7UL ^ (uint)attempt));
            ulong state = Mix(trialKey ^ 0xB5E8C3E76B64763FUL ^ (uint)attempt);
            int[] order = _permutations[attempt];
            for (int i = 0; i < order.Length; i++)
            {
                order[i] = i;
            }

            for (int i = order.Length - 1; i > 0; i--)
            {
                int other = Choose(ref state, i + 1);
                (order[i], order[other]) = (order[other], order[i]);
            }
        }
    }

    private static int Choose(ref ulong state, int count)
    {
        ulong bound = (uint)count;
        ulong rejectionThreshold = unchecked(0UL - bound) % bound;
        ulong sample;
        do
        {
            state = unchecked(state + 0x9E3779B97F4A7C15UL);
            sample = Mix(state);
        }
        while (sample < rejectionThreshold);

        return (int)(sample % bound);
    }

    private static double Unit(ulong sample) => (sample >> 11) * (1.0 / (1UL << 53));

    // SplitMix64's integer mixing keeps an address's result independent of other draws.
    private static ulong Mix(ulong value)
    {
        value = unchecked((value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94D049BB133111EBUL);
        return value ^ (value >> 31);
    }
}
