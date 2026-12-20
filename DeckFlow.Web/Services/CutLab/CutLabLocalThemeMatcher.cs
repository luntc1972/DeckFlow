using System.Text.RegularExpressions;
using DeckFlow.Core.Analysis;
using DeckFlow.Core.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Recognizes checked theme membership from local card information.</summary>
internal static partial class CutLabLocalThemeMatcher
{
    private const RegexOptions PatternOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly (string Slug, string Family, Regex Reference)[] FamilyThemes =
    [
        ("food", TokenFamilyCatalog.Food, FoodReference()),
        ("clues", TokenFamilyCatalog.Clue, ClueReference()),
        ("treasure", TokenFamilyCatalog.Treasure, TreasureReference()),
    ];

    /// <summary>Returns whether the card fits the given theme independently of EDHREC membership.</summary>
    public static bool Matches(string slug, CutLabAnalyzedCard card)
        => Matches(slug, card, TokenFamilyCatalog.GetMadeTokenFamilies(card.SemanticProfile?.OracleText));

    internal static bool Matches(string slug, CutLabAnalyzedCard card, IReadOnlySet<string> madeFamilies)
    {
        string typeLine = FrontFace(card.TypeLine);
        if (string.IsNullOrEmpty(typeLine))
        {
            typeLine = FrontFace(card.SemanticProfile?.TypeLine ?? string.Empty);
        }

        string? text = card.SemanticProfile?.OracleText;
        string normalizedSlug = slug.ToLowerInvariant();
        if (normalizedSlug == "treasures")
        {
            normalizedSlug = "treasure";
        }
        foreach (var theme in FamilyThemes)
        {
            if (theme.Slug == normalizedSlug)
            {
                return FitsFamily(text, madeFamilies, theme.Family, theme.Reference);
            }
        }
        return normalizedSlug switch
        {
            "historic" => HistoricType().IsMatch(typeLine),
            "legends" => LegendaryType().IsMatch(typeLine),
            "artifacts" => ArtifactType().IsMatch(typeLine),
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
        var parsedTexts = texts.Select(text => (Text: text, Families: TokenFamilyCatalog.GetMadeTokenFamilies(text))).ToArray();
        foreach (var theme in FamilyThemes)
        {
            if (parsedTexts.Any(parsed => FitsFamily(parsed.Text, parsed.Families, theme.Family, theme.Reference)))
            {
                themes.Add(theme.Slug);
            }
        }
        return themes;
    }

    private static string FrontFace(string typeLine)
    {
        int separator = typeLine.IndexOf(" // ", StringComparison.Ordinal);
        return separator < 0 ? typeLine : typeLine[..separator];
    }

    private static bool FitsFamily(string? text, IReadOnlySet<string> madeFamilies, string family, Regex reference) =>
        text is not null && (madeFamilies.Contains(family) || reference.IsMatch(OracleText.StripReminderText(text)));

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
