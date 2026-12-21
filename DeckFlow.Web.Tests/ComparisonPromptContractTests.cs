using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Xunit;
using DeckFlow.Core.Analysis.Comparison;
using DeckFlow.Core.Commander;

namespace DeckFlow.Web.Tests;

public sealed class ComparisonPromptContractTests
{
    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_WithDifferentTargetBrackets_UsesCurrentCommanderWording(string platform)
    {
        IComparisonPromptVariant variant = platform switch
        {
            "ChatGPT" => new ChatGptComparisonPromptVariant(),
            "Claude" => new ClaudeComparisonPromptVariant(),
            "Gemini" => new GeminiComparisonPromptVariant(),
            _ => throw new ArgumentOutOfRangeException(nameof(platform))
        };

        var deckA = CreateDeckSummary("Muldrotha", "Muldrotha, the Gravetide", 3);
        var deckB = CreateDeckSummary("Niv-Mizzet", "Niv-Mizzet, Parun", 4);
        var prompt = variant.Build(
            deckA,
            deckB,
            deckAListText: "1 Muldrotha, the Gravetide",
            deckBListText: "1 Niv-Mizzet, Parun",
            deckAComboText: "No combos detected.",
            deckBComboText: "No combos detected.",
            comparisonContextText: "",
            comparisonSchemaJson: "{}");

        Assert.Contains("Bracket 3: Clash", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Bracket 4: High-Power", prompt, StringComparison.OrdinalIgnoreCase);
        CommanderPromptContractAssertions.AssertCurrentWording(prompt, platform);
        CommanderPromptContractAssertions.AssertNoCedh(prompt);
    }

    private static DeckComparisonService.DeckComparisonDeckSummary CreateDeckSummary(
        string name, string commanderName, int bracketNumber)
    {
        return new(
            Name: name,
            CommanderName: commanderName,
            Bracket: CommanderBracketCatalog.FindByNumber(bracketNumber)!,
            MainboardCount: 99,
            Lands: 36,
            Creatures: 20,
            AverageManaValue: 3,
            ManaCurve: new Dictionary<string, int>(),
            ColorIdentity: [],
            CategorySummaries: [],
            Ramp: 10,
            Draw: 10,
            Interaction: 8,
            Wipes: 2,
            Recursion: 2,
            ClosingPower: 3,
            SharedThemes: [],
            ComboSummaries: [],
            AlmostComboSummaries: [],
            IncludedComboCount: 0,
            AlmostIncludedComboCount: 0,
            TableStats: new DeckComparisonDeckStats());
    }
}
