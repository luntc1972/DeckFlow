using System.Text.RegularExpressions;

namespace DeckFlow.Core.OracleTags;

internal static class OracleTagRolePredicates
{
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex OpponentSearch = new(
        "search (?:target|an|each) opponent'?s? library|searches? (?:target |an )?opponent'?s library|search that player's library",
        IgnoreCase);
    private static readonly Regex OwnSearch = new("search(?:es)? (?:your|their owner's) library", IgnoreCase);
    private static readonly Regex Reminder = new(@"\([^)]*\)");
    private static readonly string[] LandcyclingSuffixes =
    [
        "landcycling", "plainscycling", "islandcycling", "swampcycling",
        "mountaincycling", "forestcycling", "desertcycling"
    ];

    internal static Func<OracleTagCardFacts, bool> Get(string name) => name switch
    {
        "partner-with-fetch" => card => card.Keywords.Any(keyword => keyword.ToLowerInvariant() == "partner with"),
        "opponent-library-search" => OpponentLibrarySearch,
        "landcycling-only-search" => LandcyclingOnlySearch,
        "cycling-only-draw" => CyclingOnlyDraw,
        _ => throw new OracleTagMapException($"Unknown oracle tag role filter '{name}'.")
    };

    private static bool OpponentLibrarySearch(OracleTagCardFacts card)
    {
        var text = FoldSearchLetters(card.OracleText);
        return OpponentSearch.IsMatch(text) && !OwnSearch.IsMatch(text);
    }

    private static bool LandcyclingOnlySearch(OracleTagCardFacts card) =>
        card.Keywords.Select(keyword => keyword.ToLowerInvariant())
            .Any(keyword => LandcyclingSuffixes.Any(suffix => keyword.EndsWith(suffix, StringComparison.Ordinal))) &&
        !OwnSearch.IsMatch(FoldSearchLetters(string.Join('\n', NonCyclingLines(card.OracleText))));

    private static bool CyclingOnlyDraw(OracleTagCardFacts card) =>
        card.Keywords.Any(keyword => keyword.ToLowerInvariant().EndsWith("cycling", StringComparison.Ordinal)) &&
        !string.Join(' ', NonCyclingLines(card.OracleText)).ToLowerInvariant().Contains("draw", StringComparison.Ordinal);

    // Python re.I also matches dotted and dotless I and long S against these ASCII patterns.
    private static string FoldSearchLetters(string text) =>
        text.Replace('\u0130', 'i').Replace('\u0131', 'i').Replace('\u017F', 's');

    private static IEnumerable<string> NonCyclingLines(string text) =>
        Reminder.Replace(text, "").Split('\n')
            .Where(line => !line.ToLowerInvariant().Contains("cycling", StringComparison.Ordinal));
}
