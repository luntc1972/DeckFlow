namespace DeckFlow.Core.Goldfish;

/// <summary>Evaluates modeled effects whose quantities depend on an estimate.</summary>
internal sealed record GoldfishApproximation(
    decimal Base, GoldfishApproximationInput? Input, decimal PerInput, decimal Chance, decimal? Low, decimal? High)
{
    /// <summary>Converts an estimated quantity into a whole game amount.</summary>
    internal static int WholeAmount(decimal amount) => (int)decimal.Round(amount, 0, MidpointRounding.AwayFromZero);

    internal int MaximumBase => (int)decimal.Ceiling(Base);

    internal const int AmountCap = 10;

    internal int MaximumLifeLoss => Chance == 0 ? 0 : PerInput > 0 ? AmountCap : MaximumBase;

    /// <summary>Returns the highest possible outcome at this input without sampling.</summary>
    internal int MaximumAmount(int input) => Chance == 0 ? 0 : (int)decimal.Ceiling(CappedAmount(input));

    /// <summary>Computes the unrounded amount before applying chance.</summary>
    private decimal CappedAmount(int input) => Math.Min(AmountCap, Base + PerInput * input);

    /// <summary>Resolves the estimate using the current simulation context.</summary>
    internal int Resolve(int input, Random random)
    {
        decimal amount = CappedAmount(input);
        if (Chance == 0 || (Chance < 1 && random.NextDouble() >= (double)Chance))
        {
            return 0;
        }

        int whole = (int)amount;
        decimal fraction = amount - whole;
        return fraction > 0 && random.NextDouble() < (double)fraction ? whole + 1 : whole;
    }
}
