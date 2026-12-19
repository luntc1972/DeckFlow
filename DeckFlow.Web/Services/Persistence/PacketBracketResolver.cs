using System.Globalization;
using System.Text.RegularExpressions;
using DeckFlow.Core.Commander;

namespace DeckFlow.Web.Services;

/// <summary>Resolves Commander bracket references from saved packets.</summary>
internal static class PacketBracketResolver
{
    private static readonly ICommanderRulesetProvider RulesetProvider = new EmbeddedCommanderRulesetProvider();
    private static readonly CommanderTierReferenceParser Parser = new(RulesetProvider.Ruleset);

    /// <summary>Resolves a stored tier key or name and describes legacy or unmatched references.</summary>
    internal static (CommanderTier? Tier, string? Notice) Resolve(int? tierNumber, string? storedName)
    {
        if (Parser.TryParse(tierNumber?.ToString(CultureInfo.InvariantCulture), out var tier, out _))
        {
            return (tier, null);
        }

        if (Parser.TryParse(storedName, out tier, out var form))
        {
            var unmatchedNumberNotice = tierNumber.HasValue
                ? $"The stored bracket number {tierNumber.Value} could not be matched and the bracket was restored by name."
                : null;
            if (form != CommanderTierReferenceForm.LegacyName)
            {
                return (tier, unmatchedNumberNotice);
            }

            var legacyNotice = tier.Number == CommanderRuleset.CedhTierNumber
                ? $"This packet's old cEDH target is now {tier.Name} (Bracket {tier.Number})."
                : $"This packet used the old bracket name \"{storedName?.Trim()}\". It now restores as Bracket {tier.Number} \"{tier.Name}\".";
            return (tier, unmatchedNumberNotice is null ? legacyNotice : $"{unmatchedNumberNotice} {legacyNotice}");
        }

        if (!string.IsNullOrWhiteSpace(storedName))
        {
            return (null, $"The stored bracket \"{storedName.Trim()}\" could not be matched.");
        }

        return tierNumber.HasValue
            ? (null, $"The stored bracket number {tierNumber.Value} could not be matched.")
            : (null, null);
    }

    internal static bool IsLegacyCedhName(string? bracketName)
    {
        return string.Equals(bracketName?.Trim(), "cEDH", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Resolves only a leading bracket number from an AI comparison label.</summary>
    internal static (CommanderTier? Tier, string? Notice) ResolveComparisonLabel(string? label)
    {
        var match = Regex.Match(label?.TrimStart() ?? string.Empty, @"^Bracket\s+([0-9]+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (match.Success && Parser.TryParse(match.Groups[1].Value, out var tier, out _))
        {
            return (tier, null);
        }

        return string.IsNullOrWhiteSpace(label)
            ? (null, null)
            : (null, $"The comparison response bracket \"{label.Trim()}\" could not be matched. A leading bracket number is required.");
    }
}
