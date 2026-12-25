using System.Globalization;

namespace DeckFlow.Core.Agent;

/// <summary>Formats decimal comparisons for goal reason sentences.</summary>
internal static class AgentGoalReasonNumber
{
    /// <summary>Formats both operands and adds precision if their initial displays match.</summary>
    internal static (string Left, string Right) FormatPair(decimal left, decimal right)
    {
        var leftPlaces = DecimalPlaces(left);
        var rightPlaces = DecimalPlaces(right);
        var leftText = Format(left, leftPlaces);
        var rightText = Format(right, rightPlaces);

        // Why: Rounded operands should still explain the comparison when six decimal places can distinguish them.
        for (var places = Math.Min(leftPlaces, rightPlaces) + 1;
             left != right && leftText == rightText && places <= 6;
             places++)
        {
            leftText = Format(left, Math.Max(leftPlaces, places));
            rightText = Format(right, Math.Max(rightPlaces, places));
        }

        return (leftText, rightText);
    }

    private static int DecimalPlaces(decimal value)
    {
        var magnitude = Math.Abs(value);
        var places = 2;

        // Why: Two significant digits keep a tiny nonzero measurement from appearing as zero.
        if (magnitude is > 0 and < 0.01m)
        {
            while (magnitude < 0.1m && places < 28)
            {
                magnitude *= 10;
                places++;
            }
        }

        return places;
    }

    private static string Format(decimal value, int places) =>
        value.ToString("0." + new string('#', places), CultureInfo.InvariantCulture);
}
