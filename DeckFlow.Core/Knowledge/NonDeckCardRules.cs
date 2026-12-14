using System.Text.RegularExpressions;

namespace DeckFlow.Core.Knowledge;

internal static partial class NonDeckCardRules
{
    private static readonly HashSet<string> Layouts = new(StringComparer.OrdinalIgnoreCase)
    {
        "token",
        "double_faced_token",
        "emblem",
        "art_series",
    };

    internal static bool IsNonDeck(string? layout, IEnumerable<string?> typeWords, bool exactLayoutCase)
    {
        // Scryfall list generation matches the canonical layout names case-sensitively.
        return (layout is not null && Layouts.TryGetValue(layout, out var canonicalLayout)
            && (!exactLayoutCase || string.Equals(layout, canonicalLayout, StringComparison.Ordinal)))
            || typeWords.Any(word => string.Equals(word, "Token", StringComparison.OrdinalIgnoreCase));
    }

    internal static IEnumerable<string> GetTypeWords(string? typeLine)
    {
        if (typeLine is null)
        {
            yield break;
        }

        foreach (Match word in TypeWordRegex().Matches(typeLine))
        {
            // Preserve the invariant regex's case equivalence between K and the Kelvin sign.
            yield return word.Value.Replace('\u212A', 'K');
        }
    }

    // Regex word boundaries also treat zero-width joiners and non-joiners as word characters.
    [GeneratedRegex(@"[\w\u200C\u200D]+")]
    private static partial Regex TypeWordRegex();
}
