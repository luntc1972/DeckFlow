using System.Text.RegularExpressions;
using DeckFlow.Core.Analysis;
using DeckFlow.Core.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Grants ramp to artifact token makers when the working pool can convert their tokens into mana.</summary>
public static partial class CutLabTokenRampPass
{
    private const RegexOptions PatternOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>Wildcard for all noncreature artifact token families.</summary>
    public const string AnyArtifact = "any-artifact";

    /// <summary>Returns the union of token families enabled by the working pool's oracle texts.</summary>
    public static IReadOnlySet<string> GetEnabledTokenFamilies(IEnumerable<string?> oracleTexts)
    {
        HashSet<string> enabled = new(StringComparer.Ordinal);
        foreach (string? text in oracleTexts)
        {
            if (text is null)
            {
                continue;
            }

            string stripped = OracleText.StripReminderText(text);
            if (GrantedManaAbility().IsMatch(stripped))
            {
                enabled.Add(AnyArtifact);
            }

            foreach (Match match in TapForMana().Matches(stripped))
            {
                string noun = match.Groups["noun"].Value;
                if (noun.StartsWith("artifact", StringComparison.OrdinalIgnoreCase))
                {
                    enabled.Add(AnyArtifact);
                }
                else
                {
                    AddNamedFamilies(noun, enabled);
                }
            }

            foreach (Match match in TreasureConversion().Matches(stripped))
            {
                string sources = match.Groups["sources"].Value;
                string result = match.Groups["result"].Value;
                if (TreasureNoun().IsMatch(result)
                    || (TreasureNoun().IsMatch(sources) && OneOfEach().IsMatch(result)))
                {
                    AddNamedFamilies(sources, enabled);
                }
            }
        }

        return enabled;
    }

    /// <summary>Adds ramp in canonical role order if the card makes an enabled token family.</summary>
    public static IReadOnlyList<string> Apply(IReadOnlySet<string> enabledFamilies, string? oracleText, IReadOnlyList<string> roles)
    {
        if (oracleText is null || enabledFamilies.Count == 0 || roles.Contains(CutLabRoleKeys.Lands) || roles.Contains("ramp"))
        {
            return roles;
        }

        IReadOnlySet<string> madeFamilies = TokenFamilyCatalog.GetMadeTokenFamilies(oracleText);
        bool anyArtifactEnabled = enabledFamilies.Contains(AnyArtifact);
        if (!madeFamilies.Any(family => anyArtifactEnabled
            || ((family is TokenFamilyCatalog.Food or TokenFamilyCatalog.Clue) && enabledFamilies.Contains(family))))
        {
            return roles;
        }

        HashSet<string> updated = new(roles, StringComparer.Ordinal);
        updated.Remove(CutLabRoleKeys.Residual);
        updated.Add("ramp");
        return CutLabRoleOverrideRules.CanonicalOrder.Where(updated.Contains).ToArray();
    }

    private static void AddNamedFamilies(string text, HashSet<string> enabled)
    {
        if (FoodNoun().IsMatch(text))
        {
            enabled.Add(TokenFamilyCatalog.Food);
        }

        if (ClueNoun().IsMatch(text))
        {
            enabled.Add(TokenFamilyCatalog.Clue);
        }
    }

    [GeneratedRegex(@"(?<!\bcreature\s+)\b(?:tokens|artifacts) you control have ""\{T\}:\s*Add\b[^""]*""", PatternOptions)]
    private static partial Regex GrantedManaAbility();

    [GeneratedRegex(@"\bTap\s+[^.\r\n:]*?untapped\s+(?<noun>artifacts?|foods?|clues?)\s+you control:\s*Add\b", PatternOptions)]
    private static partial Regex TapForMana();

    [GeneratedRegex(@"\b(?:If you would create|Whenever you sacrifice)\s+(?<sources>[^.\r\n]+?),\s*(?<result>(?:instead\s+)?create\b[^.\r\n]*)", PatternOptions)]
    private static partial Regex TreasureConversion();

    [GeneratedRegex(@"\bfoods?\b", PatternOptions)]
    private static partial Regex FoodNoun();

    [GeneratedRegex(@"\bclues?\b", PatternOptions)]
    private static partial Regex ClueNoun();

    [GeneratedRegex(@"\btreasures?\b", PatternOptions)]
    private static partial Regex TreasureNoun();

    [GeneratedRegex(@"\bone of each\b", PatternOptions)]
    private static partial Regex OneOfEach();
}
