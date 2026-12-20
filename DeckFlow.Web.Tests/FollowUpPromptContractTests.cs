using DeckFlow.Core.Commander;
using DeckFlow.Web.Services.PromptBuilders.FollowUp;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class FollowUpPromptContractTests
{
    [Fact]
    public void AssertNoCedh_AcceptsTextWithoutCedh()
    {
        CommanderPromptContractAssertions.AssertNoCedh("Bracket 4: High-Power");
    }

    [Theory]
    [InlineData("cEDH")]
    [InlineData("CEDH")]
    public void AssertNoCedh_RejectsCedhRegardlessOfCase(string prompt)
    {
        Assert.Throws<Xunit.Sdk.DoesNotContainException>(
            () => CommanderPromptContractAssertions.AssertNoCedh(prompt));
    }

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

        var ruleset = CommanderRuleset.LoadEmbedded();
        Assert.Contains($"\"deck_a_bracket\": \"Bracket 3: {ruleset.GetTier(3).Name}\"", prompt, StringComparison.Ordinal);
        Assert.Contains($"\"deck_b_bracket\": \"Bracket 4: {ruleset.GetTier(4).Name}\"", prompt, StringComparison.Ordinal);
        CommanderPromptContractAssertions.AssertCurrentWording(prompt, platform);
        CommanderPromptContractAssertions.AssertNoCedh(prompt);
    }
}
