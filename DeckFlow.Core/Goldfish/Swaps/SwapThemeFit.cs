using System.Text.RegularExpressions;
using DeckFlow.Core.CutLab;

namespace DeckFlow.Core.Goldfish.Swaps;

internal sealed class SwapThemeFit
{
    private static readonly (string Slug, string Label, string CardLabel)[] Themes =
    [
        ("historic", "historic", "historic"),
        ("legendary", "legendary", "legendary"),
        ("food", "Food", "Food"),
        ("clues", "Clues", "Clue"),
        ("treasure", "Treasure", "Treasure"),
    ];

    internal SwapThemeFit(SwapEvidence evidence)
    {
        var implied = CutLabLocalThemeMatcher.ImpliedThemes(evidence.CommanderTexts);
        var themes = Themes.Where(theme => theme.Slug == "legendary"
            ? evidence.CommanderTexts.Any(text => HasLegendary(text))
            : implied.Contains(theme.Slug)).ToArray();

        if (themes.Length == 0)
        {
            Descriptions = ["not checked. Your commanders' text names none of the themes this test knows (historic, legendary, Food, Clues, Treasure)."];
            LostThemes = [];
            return;
        }

        var outgoing = Describe(evidence.Out);
        var incoming = Describe(evidence.In);
        Descriptions = outgoing.Concat(incoming).Select(card =>
            $"{card.Name}: {(card.Labels.Length == 0 ? "none" : string.Join(", ", card.Labels))}.").ToArray();
        LostThemes = themes.Where(theme => outgoing.Count(card => card.Labels.Contains(theme.Label))
                > incoming.Count(card => card.Labels.Contains(theme.Label)))
            .Select(theme => theme.CardLabel).ToArray();

        (string Name, string[] Labels)[] Describe(IReadOnlyList<SwapCardFacts> cards) =>
            cards.Select(card => (card.Name, themes.Where(theme => theme.Slug == "legendary"
                    ? HasLegendary(card.TypeLine)
                    : CutLabLocalThemeMatcher.Matches(theme.Slug, card.TypeLine, card.OracleText))
                .Select(theme => theme.Label).ToArray())).ToArray();
    }

    internal IReadOnlyList<string> Descriptions { get; }
    internal IReadOnlyList<string> LostThemes { get; }

    private static bool HasLegendary(string text) =>
        Regex.IsMatch(text, @"\blegendary\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
