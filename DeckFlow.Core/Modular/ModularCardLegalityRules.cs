using System.Text.RegularExpressions;
using DeckFlow.Core.Knowledge.CardGrounding;

namespace DeckFlow.Core.Modular;

/// <summary>Maps resolved card data to the facts used by modular compilation.</summary>
public static partial class ModularCardLegalityRules
{
    /// <summary>Creates known Commander legality facts, or returns null for incomplete data.</summary>
    public static ModularCardLegalityFacts? CreateFacts(string? typeLine, IReadOnlyList<string?> oracleTexts,
        IReadOnlyList<string>? colorIdentity, IReadOnlyDictionary<string, string>? legalities)
    {
        if (legalities is null || !legalities.TryGetValue("commander", out var status))
        {
            return null;
        }

        var banned = string.Equals(status, "banned", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status, "not_legal", StringComparison.OrdinalIgnoreCase);
        if (!banned && !string.Equals(status, "legal", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (colorIdentity is null)
        {
            return null;
        }

        return new ModularCardLegalityFacts
        {
            ColorIdentity = Array.AsReadOnly(colorIdentity.ToArray()),
            IsBanned = banned,
            IsSingletonExempt = CardGroundingRules.IsBasicLandTypeLine(typeLine)
                || oracleTexts.Any(text => text is not null && (text.Contains("A deck can have any number of cards named", StringComparison.OrdinalIgnoreCase)
                    || LimitedCopiesRegex().IsMatch(text))),
        };
    }

    [GeneratedRegex(@"A deck can have up to \w+ cards named", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LimitedCopiesRegex();
}
