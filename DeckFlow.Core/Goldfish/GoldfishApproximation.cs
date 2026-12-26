namespace DeckFlow.Core.Goldfish;

internal sealed record GoldfishApproximation(
    decimal Base, GoldfishApproximationInput? Input, decimal PerInput, decimal Chance, decimal? Low, decimal? High)
{
    internal static int WholeAmount(decimal amount) => (int)decimal.Round(amount, 0, MidpointRounding.AwayFromZero);

    internal int MaximumBase => (int)decimal.Ceiling(Base);

    internal const int AmountCap = 10;

    internal int MaximumLifeLoss => Chance == 0 ? 0 : PerInput > 0 ? AmountCap : MaximumBase;

    internal int Resolve(int input, Random random)
    {
        decimal amount = Math.Min(AmountCap, Base + PerInput * input);
        if (Chance == 0 || (Chance < 1 && random.NextDouble() >= (double)Chance))
        {
            return 0;
        }

        int whole = (int)amount;
        decimal fraction = amount - whole;
        return fraction > 0 && random.NextDouble() < (double)fraction ? whole + 1 : whole;
    }
}
