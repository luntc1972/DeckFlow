using System.Text.RegularExpressions;
using DeckFlow.Core.Analysis;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Recognizes checked theme membership from local card information.</summary>
internal static partial class CutLabLocalThemeMatcher
{
    private const RegexOptions PatternOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>Returns whether the card fits the given theme independently of EDHREC membership.</summary>
    public static bool Matches(string slug, CutLabAnalyzedCard card)
    {
        string typeLine = FrontFace(card.TypeLine);
        if (string.IsNullOrEmpty(typeLine))
        {
            typeLine = FrontFace(card.SemanticProfile?.TypeLine ?? string.Empty);
        }

        string? text = card.SemanticProfile?.OracleText;
        return slug.ToLowerInvariant() switch
        {
            "historic" => HistoricType().IsMatch(typeLine),
            "legends" => LegendaryType().IsMatch(typeLine),
            "artifacts" => ArtifactType().IsMatch(typeLine),
            "food" => FitsFamily(text, TokenFamilyCatalog.Food, FoodReference()),
            "clues" => FitsFamily(text, TokenFamilyCatalog.Clue, ClueReference()),
            "treasure" or "treasures" => FitsFamily(text, TokenFamilyCatalog.Treasure, TreasureReference()),
            "tokens" => text is not null && TokenCreation().IsMatch(text),
            _ => false,
        };
    }

    /// <summary>Returns themes implied by commander rules text in a fixed order.</summary>
    public static IReadOnlyList<string> ImpliedThemes(IEnumerable<CutLabAnalyzedCard> commanders)
    {
        // Why: Commander type lines are usually Legendary, and incidental artifact or token references do not imply those themes.
        string?[] texts = commanders.Select(commander => commander.SemanticProfile?.OracleText).ToArray();
        List<string> themes = [];
        if (texts.Any(text => text is not null && HistoricReference().IsMatch(text)))
        {
            themes.Add("historic");
        }
        if (texts.Any(text => FitsFamily(text, TokenFamilyCatalog.Food, FoodReference())))
        {
            themes.Add("food");
        }
        if (texts.Any(text => FitsFamily(text, TokenFamilyCatalog.Clue, ClueReference())))
        {
            themes.Add("clues");
        }
        if (texts.Any(text => FitsFamily(text, TokenFamilyCatalog.Treasure, TreasureReference())))
        {
            themes.Add("treasure");
        }
        return themes;
    }

    private static string FrontFace(string typeLine)
    {
        int separator = typeLine.IndexOf(" // ", StringComparison.Ordinal);
        return separator < 0 ? typeLine : typeLine[..separator];
    }

    private static bool FitsFamily(string? text, string family, Regex reference) =>
        text is not null && (TokenFamilyCatalog.MakesToken(text, family) || reference.IsMatch(OracleText.StripReminderText(text)));

    [GeneratedRegex(@"\bhistoric\b", PatternOptions)]
    private static partial Regex HistoricReference();

    [GeneratedRegex(@"\b(?:Artifact|Legendary|Saga)\b", PatternOptions)]
    private static partial Regex HistoricType();

    [GeneratedRegex(@"\bLegendary\b", PatternOptions)]
    private static partial Regex LegendaryType();

    [GeneratedRegex(@"\bArtifact\b", PatternOptions)]
    private static partial Regex ArtifactType();

    [GeneratedRegex(@"\bFoods?\b", PatternOptions)]
    private static partial Regex FoodReference();

    [GeneratedRegex(@"\b(?:Clues?|investigates?)\b", PatternOptions)]
    private static partial Regex ClueReference();

    [GeneratedRegex(@"\bTreasures?\b", PatternOptions)]
    private static partial Regex TreasureReference();

    [GeneratedRegex(@"\bcreates?\b[^.]*\btokens?\b", PatternOptions)]
    private static partial Regex TokenCreation();
}
