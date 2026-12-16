using DeckFlow.Web.Models;
using DeckFlow.Web.Services.PromptBuilders.Primer;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class PrimerPromptContractTests
{
    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_WithFullCedhPrimerAtTierFive_UsesCurrentCommanderWordingAndOmitsManaCrypt(string platform)
    {
        IPrimerPromptVariant variant = platform switch
        {
            "ChatGPT" => new ChatGptPrimerPromptVariant(),
            "Claude" => new ClaudePrimerPromptVariant(),
            "Gemini" => new GeminiPrimerPromptVariant(),
            _ => throw new ArgumentOutOfRangeException(nameof(platform))
        };

        var sections = PrimerSectionCatalog.AllSections;
        var request = new DeckPrimerRequest
        {
            Format = "Commander",
            DeckName = "Atraxa Primer",
            TargetCommanderBracket = "Unlimited",
            PrimerStyle = PrimerOutputStyle.FullCedh,
            SelectedSectionIds = sections.Select(section => section.Id).ToList()
        };

        var prompt = variant.Build(
            request,
            decklistText: "1 Atraxa, Praetors' Voice",
            selectedSections: sections,
            comboResult: null,
            top16Entries: null,
            categoryDistribution: null,
            bracketNumber: 5);

        Assert.Contains("target_bracket: Bracket 5: Unlimited", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Add cEDH-depth guidance for fast mana", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Mana Crypt", prompt, StringComparison.OrdinalIgnoreCase);
        CommanderPromptContractAssertions.AssertCurrentWording(prompt, platform);
    }
}
