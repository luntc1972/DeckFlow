namespace DeckFlow.Web.Services.CutLab;

/// <summary>Rounds Cut Lab proportions to whole percentages.</summary>
internal static class CutLabPercent
{
    /// <summary>Converts a proportion to an integer percentage, rounding midpoints away from zero.</summary>
    internal static int Round(double share)
        => (int)Math.Round(share * 100, MidpointRounding.AwayFromZero);
}
