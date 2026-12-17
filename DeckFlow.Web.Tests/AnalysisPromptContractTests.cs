using DeckFlow.Core.Commander;
using DeckFlow.Web.Services.PromptBuilders.Analysis;
using DeckFlow.Web.Services.PromptBuilders.Bracket;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class AnalysisPromptContractTests
{
    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_WithComputedBracketFacts_UsesCurrentCommanderBracketContract(string platformName)
    {
        var ruleset = new EmbeddedCommanderRulesetProvider().Ruleset;
        var assessment = new CommanderEvaluator(ruleset).Evaluate(["Sol Ring"], CommanderComboEvidence.CheckedNone);
        var facts = BracketClassificationFactsRenderer.Render(assessment, ruleset);
        var prompt = AnalysisPromptParityHarness.Build(platformName, new AnalysisPromptEnrichments(BracketFactsText: facts));

        string[] forbiddenFragments =
        [
            "single most important",
            "driven primarily",
            "winning line by about turn",
            "above any other factor",
            "re-confirm",
            "October 2025",
            "not a minimum or floor",
            "Bracket 3: Upgraded",
            "Bracket 4: Optimized",
            "Bracket 4 (Optimized)",
            "Bracket 3 (Upgraded)"
        ];

        foreach (var fragment in forbiddenFragments)
        {
            Assert.DoesNotContain(fragment, prompt, StringComparison.OrdinalIgnoreCase);
        }

        CommanderPromptContractAssertions.AssertNoCedh(prompt);
        Assert.DoesNotMatch(@"(?i)below\s+\d", prompt);
        Assert.Contains($"Commander ruleset effective {ruleset.EffectiveDate:yyyy-MM-dd}.", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("lower bound set by the deck's cards under the Commander ruleset", prompt, StringComparison.OrdinalIgnoreCase);
    }
}
