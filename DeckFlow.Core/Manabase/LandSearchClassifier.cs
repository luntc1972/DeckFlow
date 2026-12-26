using System.Text.RegularExpressions;

namespace DeckFlow.Core.Manabase;

/// <summary>
/// Classifies land targets in library searches for fetch lands and ramp.
/// </summary>
public static partial class LandSearchClassifier
{
    // Why: IsTutorCard and the Web fetch-land gate need the same definition of a land-only fetch land.
    /// <summary>
    /// Determines whether a card's front face is a land and all of its library searches are land-only.
    /// </summary>
    /// <param name="typeLine">The full card type line, if available.</param>
    /// <param name="oracleText">The oracle text to search for library-search clauses.</param>
    /// <returns>True if the front face is a land and every library search targets only lands.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="oracleText"/> is null.</exception>
    public static bool IsLandOnlyFetchLand(string? typeLine, string oracleText)
    {
        ArgumentNullException.ThrowIfNull(oracleText);
        if (!CardTypeLine.FrontFace(typeLine).Contains("Land", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }


        int searchCount = LibrarySearchPhraseRegex().Count(oracleText);
        MatchCollection matches = LibrarySearchTargetRegex().Matches(oracleText);

        // Why: every search must parse as a land-only target; an unparsed search may find a nonland card.
        if (searchCount == 0 || matches.Count != searchCount)
        {
            return false;
        }

        foreach (Match match in matches)
        {
            if (!IsLandOnlyTarget(GetTargetTokens(match)))
            {
                return false;
            }
        }

        return true;
    }

    // Why: Cut Lab's role tally and Manabase's ramp rules both call this, so loosening it moves both.
    // It shares text parsing only; the ramp rules themselves stay separate (ADR 0003).
    /// <summary>
    /// Determines whether a library search targets only basic land types and puts the card
    /// onto the battlefield in the same sentence.
    /// </summary>
    /// <param name="rulesText">Oracle text with reminder text already stripped.</param>
    /// <returns>True if at least one search qualifies. Generic land targets are excluded.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rulesText"/> is null.</exception>
    public static bool PutsTypedLandOntoBattlefield(string rulesText)
    {
        ArgumentNullException.ThrowIfNull(rulesText);
        MatchCollection searches = LibrarySearchPhraseRegex().Matches(rulesText);
        for (int i = 0; i < searches.Count; i++)
        {
            int start = searches[i].Index;
            int end = i + 1 < searches.Count ? searches[i + 1].Index : rulesText.Length;
            string clause = rulesText[start..end].Split('.', '!', '?')[0];
            Match match = LibrarySearchTargetRegex().Match(clause);
            if (!match.Success)
            {
                continue;
            }

            string[] tokens = GetTargetTokens(match);
            if (IsLandOnlyTarget(tokens)
                && !tokens.Any(static token => token is "land" or "lands")
                && clause[(match.Index + match.Length)..].Contains("onto the battlefield", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string[] GetTargetTokens(Match match) =>
        match.Groups["target"].Value.ToLowerInvariant().Replace(',', ' ')
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static bool IsLandOnlyTarget(string[] tokens) =>
        tokens.All(static token => LandSearchTypeTokens.Contains(token) || LandSearchQualifierTokens.Contains(token))
        && tokens.Any(LandSearchTypeTokens.Contains);

    // Why: even a fully recognized target needs a land type to establish that it only finds lands.
    private static readonly HashSet<string> LandSearchTypeTokens = new(StringComparer.Ordinal)
    {
        "land", "lands", "plains", "island", "swamp", "mountain", "forest",
    };

    // Why: an unknown qualifier may allow the search to find a nonland card.
    private static readonly HashSet<string> LandSearchQualifierTokens = new(StringComparer.Ordinal)
    {
        "a", "an", "up", "to", "one", "two", "three", "or", "and", "basic", "snow", "card", "cards",
    };

    // Why: an unrecognized search form should retain its tutor role.
    [GeneratedRegex(@"search your library for (?<target>.+?\bcards?\b)(?=,|\.| and put| then| that share a land type)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LibrarySearchTargetRegex();

    // Why: counts every library search so one the target regex cannot parse disqualifies the card.
    [GeneratedRegex("search your library for", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LibrarySearchPhraseRegex();
}
