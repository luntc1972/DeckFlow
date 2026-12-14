using System.Text.RegularExpressions;

namespace DeckFlow.Core.Knowledge;

internal static partial class NonDeckCardRules
{
    private const string TokenType = "Token";

    internal static bool IsNonDeck(string? layout, IEnumerable<string?> listedTypes) =>
        Classify(layout is not null && NonDeckCardLayouts.Contains(layout), listedTypes,
            type => string.Equals(type, TokenType, StringComparison.OrdinalIgnoreCase));

    internal static bool IsNonDeckFromTypeLines(string? layout, IEnumerable<string?> typeLines) =>
        Classify(NonDeckCardLayouts.ContainsExact(layout), typeLines.SelectMany(GetTypeWords),
            word => word is not null && TokenWordRegex().IsMatch(word));

    private static bool Classify(bool knownLayout, IEnumerable<string?> typeWords, Func<string?, bool> isToken) =>
        knownLayout || typeWords.Any(isToken);

    private static IEnumerable<string> GetTypeWords(string? typeLine)
    {
        if (typeLine is null)
        {
            yield break;
        }

        foreach (Match word in TypeWordRegex().Matches(typeLine))
        {
            yield return word.Value;
        }
    }

    // Regex word boundaries also treat zero-width joiners and non-joiners as word characters.
    [GeneratedRegex(@"[\w\u200C\u200D]+")]
    private static partial Regex TypeWordRegex();

    [GeneratedRegex(@"\A" + TokenType + @"\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TokenWordRegex();
}
