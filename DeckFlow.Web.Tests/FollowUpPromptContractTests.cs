using DeckFlow.Web.Services.PromptBuilders.FollowUp;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class FollowUpPromptContractTests
{
    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_WithComparisonBracketLabels_UsesCurrentCommanderWording(string platform)
    {
        IFollowUpPromptVariant variant = platform switch
        {
            "ChatGPT" => new ChatGptFollowUpPromptVariant(),
            "Claude" => new ClaudeFollowUpPromptVariant(),
            "Gemini" => new GeminiFollowUpPromptVariant(),
            _ => throw new ArgumentOutOfRangeException(nameof(platform))
        };

        const string comparisonSchemaJson = """
            {
              "deck_a_bracket": "Bracket 3: Clash",
              "deck_b_bracket": "Bracket 4: High-Power"
            }
            """;

        var prompt = variant.Build(comparisonSchemaJson);

        Assert.Contains("\"deck_a_bracket\": \"Bracket 3: Clash\"", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"deck_b_bracket\": \"Bracket 4: High-Power\"", prompt, StringComparison.OrdinalIgnoreCase);
        CommanderPromptContractAssertions.AssertCurrentWording(prompt, platform);
        CommanderPromptContractAssertions.AssertNoCedh(prompt);
    }
}
