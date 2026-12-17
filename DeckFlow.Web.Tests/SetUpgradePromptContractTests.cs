using DeckFlow.Core.Commander;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services.PromptBuilders.SetUpgrade;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class SetUpgradePromptContractTests
{
    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_WithTargetBracket_UsesCurrentCommanderWording(string platform)
    {
        var rulesetProvider = new EmbeddedCommanderRulesetProvider();
        ISetUpgradePromptVariant variant = platform switch
        {
            "ChatGPT" => new ChatGptSetUpgradePromptVariant(rulesetProvider),
            "Claude" => new ClaudeSetUpgradePromptVariant(rulesetProvider),
            "Gemini" => new GeminiSetUpgradePromptVariant(rulesetProvider),
            _ => throw new ArgumentOutOfRangeException(nameof(platform))
        };

        var request = new DeckAnalysisRequest
        {
            Format = "Commander",
            TargetCommanderBracket = "Clash",
            SetUpgradeFocus = "both"
        };
        var prompt = variant.Build(
            request,
            decklistText: "1 Muldrotha, the Gravetide",
            deckProfileJson: "{}",
            commanderName: "Muldrotha, the Gravetide",
            generatedSetPacket: "Set card reference",
            bannedCards: []);

        Assert.Contains("target_bracket: Bracket 3: Clash", prompt, StringComparison.OrdinalIgnoreCase);
        CommanderPromptContractAssertions.AssertCurrentWording(prompt, platform);
        CommanderPromptContractAssertions.AssertNoCedh(prompt);
    }
}
