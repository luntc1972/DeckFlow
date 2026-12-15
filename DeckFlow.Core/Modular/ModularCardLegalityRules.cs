using System.Text.RegularExpressions;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Knowledge.CardGrounding;

namespace DeckFlow.Core.Modular;

/// <summary>Maps resolved card data to the facts used by modular compilation.</summary>
public static partial class ModularCardLegalityRules
{
    /// <summary>Creates known Commander legality facts, or returns null for incomplete data or an unreadable copy cap.</summary>
    public static ModularCardLegalityFacts? CreateFacts(string cardName, string? typeLine, IReadOnlyList<string?> oracleTexts,
        IReadOnlyList<string>? colorIdentity, IReadOnlyDictionary<string, string>? legalities, CommanderBanResolver? banResolver = null)
    {
        var status = legalities?.GetValueOrDefault("commander");
        bool? banned = (banResolver ?? CommanderBanResolver.Default).Resolve(cardName, upstreamCommanderStatus: status).Status switch
        {
            CommanderBanStatus.Banned => true,
            CommanderBanStatus.Legal => false,
            _ when string.Equals(status, CommanderLegalityStatus.Banned, StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, CommanderLegalityStatus.NotLegal, StringComparison.OrdinalIgnoreCase) => true,
            _ when string.Equals(status, CommanderLegalityStatus.Legal, StringComparison.OrdinalIgnoreCase) => false,
            _ => null,
        };

        if (banned is null)
        {
            return null;
        }

        if (colorIdentity is null)
        {
            return null;
        }

        var unlimitedCopies = CardGroundingRules.IsBasicLandTypeLine(typeLine);
        int? maxCopies = null;
        if (!unlimitedCopies)
        {
            var matches = oracleTexts.OfType<string>()
                .SelectMany(text => CopyCapRegex().Matches(text).Cast<Match>())
                .ToArray();
            unlimitedCopies = matches.Any(match => !match.Groups[1].Success);
            var limitedCopy = matches.FirstOrDefault();
            if (!unlimitedCopies && limitedCopy is not null)
            {
                maxCopies = ParseCopyCap(limitedCopy.Groups[1].Value);
                // Why: Fail closed; an unreadable cap must not grant unlimited copies.
                if (maxCopies is null)
                {
                    return null;
                }
            }
        }

        return new ModularCardLegalityFacts
        {
            ColorIdentity = Array.AsReadOnly(colorIdentity.ToArray()),
            IsBanned = banned.Value,
            IsSingletonExempt = unlimitedCopies || maxCopies is not null,
            MaxCopies = maxCopies,
        };
    }

    private static int? ParseCopyCap(string value)
    {
        if (int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count))
        {
            return count;
        }

        return value.ToLowerInvariant() switch
        {
            "two" => 2,
            "three" => 3,
            "four" => 4,
            "five" => 5,
            "six" => 6,
            "seven" => 7,
            "eight" => 8,
            "nine" => 9,
            "ten" => 10,
            "eleven" => 11,
            "twelve" => 12,
            _ => null,
        };
    }

    [GeneratedRegex(@"A deck can have (?:any number of|up to (\w+)) cards named", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CopyCapRegex();
}
