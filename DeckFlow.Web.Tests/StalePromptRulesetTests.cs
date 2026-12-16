using DeckFlow.Web.Models;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class StalePromptRulesetTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t")]
    public void Detect_StoredRulesetIsAbsent_ReturnsLegacyMismatch(string? storedRulesetId)
    {
        var mismatch = Assert.IsType<StalePromptRuleset>(StalePromptRuleset.Detect(storedRulesetId, "current"));

        Assert.Null(mismatch.StoredRulesetId);
        Assert.Equal("current", mismatch.CurrentRulesetId);
        Assert.Contains("predates rulesets", mismatch.Message);
        Assert.Contains("current", mismatch.Message);
    }

    [Fact]
    public void Detect_StoredRulesetDiffers_ReturnsBothIds()
    {
        var mismatch = Assert.IsType<StalePromptRuleset>(StalePromptRuleset.Detect("archived", "current"));

        Assert.Equal("archived", mismatch.StoredRulesetId);
        Assert.Equal("current", mismatch.CurrentRulesetId);
        Assert.Contains("archived", mismatch.Message);
        Assert.Contains("current", mismatch.Message);
    }

    [Fact]
    public void Detect_StoredRulesetMatches_ReturnsNull()
        => Assert.Null(StalePromptRuleset.Detect("current", "current"));

    [Fact]
    public void DetectForStoredPrompts_OnlyBlankOutputs_ReturnsNull()
        => Assert.Null(StalePromptRuleset.DetectForStoredPrompts(null, "current", null, "", " \t"));

    [Fact]
    public void DetectForStoredPrompts_LaterOutputContainsText_ReturnsMismatch()
        => Assert.NotNull(StalePromptRuleset.DetectForStoredPrompts(null, "current", null, " ", "Prompt"));
}
