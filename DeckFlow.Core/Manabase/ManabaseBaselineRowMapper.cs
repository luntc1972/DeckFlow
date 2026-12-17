namespace DeckFlow.Core.Manabase;

public static class ManabaseBaselineRowMapper
{
    public static (int Row, bool IsApproximate) Map(int tier, bool cedhIntent, ManabaseBaselineScale scale)
    {
        if (scale == ManabaseBaselineScale.December2026)
        {
            return (tier, false);
        }

        return tier switch
        {
            1 => (2, false),
            2 => (2, false),
            3 => (3, true),
            4 => (4, true),
            5 when cedhIntent => (5, false),
            5 => (4, true),
            _ => throw new ArgumentOutOfRangeException(nameof(tier))
        };
    }
}
