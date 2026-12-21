using DeckFlow.Core.Bracket;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Pins complete Bracket prompts before the computed reasons renderer changes.</summary>
public sealed class BracketPromptByteIdentityTests
{
    /// <summary>Pins classification without a balancer target.</summary>
    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Classification_MatchesGolden(string platformName)
    {
        var ruleset = new EmbeddedCommanderRulesetProvider().Ruleset;
        var assessment = new CommanderEvaluator(ruleset).Evaluate(["Cyclonic Rift"], CommanderComboEvidence.CheckedNone);
        var actual = BuildRegistry().Build(AiPlatform.Normalize(platformName), assessment, "Literal classification deck", ruleset);

        Assert.Equal(BracketPromptGoldens.Classification(platformName),
            PacketByteIdentityFixtures.NormalizeForGoldenComparison(actual), StringComparer.Ordinal);
    }

    /// <summary>Pins every computed reason and the closer for a lower balancer target.</summary>
    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Balancer_MatchesGolden(string platformName)
    {
        var ruleset = new EmbeddedCommanderRulesetProvider().Ruleset;
        var assessment = new CommanderEvaluator(ruleset).Evaluate(
            ["Cyclonic Rift", "The One Ring", "Mana Vault", "Mox Diamond", "Armageddon", "Ravages of War", "Time Warp", "Temporal Manipulation"],
            CommanderComboEvidence.FromPairs(
            [
                new CommanderTwoCardCombo("Thassa's Oracle", "Demonic Consultation"),
                new CommanderTwoCardCombo("Thassa's Oracle", "Tainted Pact"),
            ]),
            targetTier: 2);
        var actual = BuildRegistry().Build(AiPlatform.Normalize(platformName), assessment, "Literal balancer deck", ruleset);

        Assert.Equal(BracketPromptGoldens.Balancer(platformName),
            PacketByteIdentityFixtures.NormalizeForGoldenComparison(actual), StringComparer.Ordinal);
    }

    /// <summary>Pins unavailable combo detection and provisional floor.</summary>
    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void ComboDetectionUnavailable_MatchesGolden(string platformName)
    {
        var ruleset = new EmbeddedCommanderRulesetProvider().Ruleset;
        var assessment = new CommanderEvaluator(ruleset).Evaluate(["Time Warp"], CommanderComboEvidence.Unavailable);
        var actual = BuildRegistry().Build(AiPlatform.Normalize(platformName), assessment, "Literal unavailable combo deck", ruleset);

        Assert.Equal(BracketPromptGoldens.ComboDetectionUnavailable(platformName),
            PacketByteIdentityFixtures.NormalizeForGoldenComparison(actual), StringComparer.Ordinal);
    }

    private static BracketPromptVariantRegistry BuildRegistry() =>
        new(new IBracketPromptVariant[]
        {
            new ChatGptBracketPromptVariant(),
            new ClaudeBracketPromptVariant(),
            new GeminiBracketPromptVariant(),
        });
}
