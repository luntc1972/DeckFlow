using System.Text.RegularExpressions;

namespace DeckFlow.Core.Knowledge.Discovery;

internal static class DiscoveryFilterValidation
{
    internal static bool IsValidTypeLine(string value)
        => Regex.IsMatch(value, @"\A[A-Za-z-]+\z");

    internal static bool IsValidOracleText(string value)
        => !string.IsNullOrWhiteSpace(value) && !value.Contains('"') && !value.Contains('\\');
}
