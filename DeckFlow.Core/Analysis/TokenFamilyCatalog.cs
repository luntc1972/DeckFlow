using System.Text.RegularExpressions;

namespace DeckFlow.Core.Analysis;

/// <summary>Identifies noncreature artifact token families explicitly made by a card.</summary>
public static partial class TokenFamilyCatalog
{
    private const RegexOptions PatternOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string FamilyNoun = @"Food|Clue|Treasure|Powerstone|Gold|Map|Blood|Incubator|Junk|artifact";
    private const string Count = @"(?:a|an|one|two|three|four|five|six|seven|eight|nine|ten|X|\d+|(?:twice )?that many|a number of)";
    private const string Descriptor = @"(?:tapped|untapped|\d+/\d+|[X*]/[X*]|white|blue|black|red|green|colorless|multicolored|legendary|artifact|creature)";
    private const string Item = @"(?:(?:" + Count + @"\s+)(?:(?!(?:opponents?|players?)\b)[\w/]+\s+)*?|(?:" + Descriptor + @"\s+)*?(?:" + FamilyNoun + @")\s+)tokens?\b";

    /// <summary>The Food token family.</summary>
    public const string Food = "food";

    /// <summary>The Clue token family.</summary>
    public const string Clue = "clue";

    /// <summary>The Treasure token family.</summary>
    public const string Treasure = "treasure";

    /// <summary>Other noncreature artifact token families.</summary>
    public const string OtherArtifact = "other-artifact";

    /// <summary>Returns the families of noncreature artifact tokens the card's controller creates.</summary>
    public static IReadOnlySet<string> GetMadeTokenFamilies(string? oracleText)
    {
        var families = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(oracleText))
        {
            return families;
        }

        foreach (string sentence in OracleText.StripReminderText(oracleText).Split('.'))
        {
            foreach (Match verb in MakerVerbRegex().Matches(sentence))
            {
                if (ExcludedSubjectRegex().IsMatch(sentence.AsSpan(0, verb.Index))
                    || TriggerConditionRegex().IsMatch(sentence.AsSpan(0, verb.Index)))
                {
                    continue;
                }

                if (verb.Value.StartsWith("investigate", StringComparison.OrdinalIgnoreCase))
                {
                    families.Add(Clue);
                    continue;
                }

                // Why: Only the list governed by this create verb counts; later actions may consume tokens.
                Match item = FirstItemRegex().Match(sentence, verb.Index + verb.Length);
                while (item.Success)
                {
                    AddFamily(item.Value, families);
                    item = NextItemRegex().Match(sentence, item.Index + item.Length);
                }
            }

            foreach (Match passive in PassiveMakerRegex().Matches(sentence))
            {
                AddFamily(passive.Groups["item"].Value, families);
            }
        }

        return families;
    }

    /// <summary>Returns whether the card explicitly makes the specified token family.</summary>
    public static bool MakesToken(string? oracleText, string family)
        => GetMadeTokenFamilies(oracleText).Contains(family);

    private static void AddFamily(string item, HashSet<string> families)
    {
        Match match = FamilyItemRegex().Match(item);
        if (!match.Success || CreatureRegex().IsMatch(item))
        {
            return;
        }

        families.Add(match.Groups["noun"].Value.ToLowerInvariant() switch
        {
            Food => Food,
            Clue => Clue,
            Treasure => Treasure,
            _ => OtherArtifact,
        });
    }

    [GeneratedRegex(@"\b(?:creates?|investigates?)\b", PatternOptions)]
    private static partial Regex MakerVerbRegex();

    [GeneratedRegex(@"\b(?:would|(?:its controller|that player|target opponent|an opponent|each opponent|target player)(?:\s+(?:may|must|also|then))*)\s*$", PatternOptions)]
    private static partial Regex ExcludedSubjectRegex();

    // Why: Verbs before a trigger's comma describe its condition, not its effect.
    [GeneratedRegex(@"\bwhenever\b[^,;:]*$", PatternOptions)]
    private static partial Regex TriggerConditionRegex();

    [GeneratedRegex(@"\G\s+(?:your choice of\s+)?" + Item, PatternOptions)]
    private static partial Regex FirstItemRegex();

    [GeneratedRegex(@"\G(?:\s*,\s*(?:(?:and|or)\s+)?|\s+(?:and|or)\s+)" + Item, PatternOptions)]
    private static partial Regex NextItemRegex();

    [GeneratedRegex(@"\b(?<item>(?:" + FamilyNoun + @")\s+tokens?)\s+(?:is|are)\s+created\b", PatternOptions)]
    private static partial Regex PassiveMakerRegex();

    [GeneratedRegex(@"\b(?<noun>" + FamilyNoun + @")\s+tokens?\b", PatternOptions)]
    private static partial Regex FamilyItemRegex();

    [GeneratedRegex(@"\bcreature\s+tokens?\b", PatternOptions)]
    private static partial Regex CreatureRegex();
}
