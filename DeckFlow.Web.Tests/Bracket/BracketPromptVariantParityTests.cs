using System.Globalization;
using System.Text.RegularExpressions;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Verifies the common Bracket prompt contract on all three platforms.</summary>
public sealed class BracketPromptVariantParityTests
{
    private static CommanderRuleset Ruleset { get; } = new EmbeddedCommanderRulesetProvider().Ruleset;

    private static string Build(string platformName, CommanderAssessment assessment)
        => new BracketPromptVariantRegistry(
        [
            new ChatGptBracketPromptVariant(),
            new ClaudeBracketPromptVariant(),
            new GeminiBracketPromptVariant(),
        ]).Build(AiPlatform.Normalize(platformName), assessment, "Parity deck", Ruleset);

    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_ClassificationBlock_AppearsInAllThreeVariants(string platformName)
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(["Cyclonic Rift"], CommanderComboEvidence.CheckedNone);

        var result = Build(platformName, assessment);

        Assert.Contains("WHY THIS BRACKET", result, StringComparison.Ordinal);
        Assert.Contains("Bracket 3: Clash", result, StringComparison.Ordinal);
        Assert.Contains("Commander ruleset effective", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ChatGPT", null)]
    [InlineData("Claude", null)]
    [InlineData("Gemini", null)]
    [InlineData("ChatGPT", 2)]
    [InlineData("Claude", 2)]
    [InlineData("Gemini", 2)]
    public void Build_NamedCardGuard_AppearsInAllThreeVariants(string platformName, int? targetTier)
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Cyclonic Rift"], CommanderComboEvidence.CheckedNone, targetTier: targetTier);

        var result = Build(platformName, assessment);

        Assert.Contains("real, Commander-legal cards", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sure exist", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unsure", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("name or text", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("say so plainly", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("do not guess", result, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_BalancerBlock_AbsentWhenAtOrBelowTarget(string platformName)
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Cyclonic Rift"], CommanderComboEvidence.CheckedNone, targetTier: 3);

        Assert.DoesNotContain("FLOOR VIOLATIONS", Build(platformName, assessment), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_ComboUnavailable_DisclosesProvisionalFloor(string platformName)
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate([], CommanderComboEvidence.Unavailable);

        var result = Build(platformName, assessment);

        Assert.Contains("Two-card combo detection unavailable", result, StringComparison.Ordinal);
        Assert.Contains("Provisional floor", result, StringComparison.Ordinal);
        Assert.DoesNotContain("No two-card win combos detected", result, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_FloorFiveTargetFour_UsesRulesetDateAndCurrentAdvice(string platformName)
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            [
                "Armageddon", "Ancient Tomb", "Chrome Mox", "Cyclonic Rift", "Demonic Tutor", "Mana Vault",
                "Mystical Tutor", "Rhystic Study", "Smothering Tithe", "The One Ring", "Vampiric Tutor",
            ],
            CommanderComboEvidence.CheckedNone,
            targetTier: 4);
        Assert.Equal(5, assessment.Floor);
        Assert.Equal(4, assessment.TargetTier);

        var result = Build(platformName, assessment);

        Assert.Contains("Bracket 5: Unlimited", result, StringComparison.Ordinal);
        Assert.Contains("FLOOR VIOLATIONS", result, StringComparison.Ordinal);
        Assert.Contains("STARTER CUTS to reach B4 High-Power", result, StringComparison.Ordinal);
        Assert.Contains("at most 6 Game Changers, at most 3 of them Permanent Fast Mana", result, StringComparison.Ordinal);
        Assert.Contains("Remove mass land denial: Armageddon", result, StringComparison.Ordinal);
        Assert.Contains(Ruleset.EffectiveDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), result, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\bbelow\s+\d", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), result);

        string[] staleText =
        [
            "re-confirm", "October 2025", "single most important", "driven primarily", "winning line by about turn",
            "above any other factor", "Bracket 3: Upgraded", "Bracket 4: Optimized", "Bracket 4 (Optimized)",
            "Bracket 3 (Upgraded)", "cEDH",
        ];
        Assert.All(staleText, text => Assert.DoesNotContain(text, result, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_B3Target_StatesGameChangerLimitsAndListsViolations(string platformName)
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Cyclonic Rift", "Demonic Tutor", "Rhystic Study", "The One Ring"],
            CommanderComboEvidence.CheckedNone,
            targetTier: 3);

        var result = Build(platformName, assessment);

        Assert.Contains("FLOOR VIOLATIONS", result, StringComparison.Ordinal);
        Assert.Contains("4 Game Changers: Cyclonic Rift; Demonic Tutor; Rhystic Study; The One Ring", result, StringComparison.Ordinal);
        Assert.Contains("Keep at most 3 Game Changers, none of them Permanent Fast Mana.", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_FloorFiveWithOnePermanentFastManaCard_ExplainsFloorAndUsesSingularViolations(string platformName)
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Armageddon", "Mana Vault"], CommanderComboEvidence.CheckedNone, targetTier: 2);

        var result = Build(platformName, assessment);

        Assert.Contains("- Tier 4 is ruled out by mass land denial.", result, StringComparison.Ordinal);
        Assert.Contains("- 1 Game Changer: Mana Vault.", result, StringComparison.Ordinal);
        Assert.Contains("- 1 Permanent Fast Mana Game Changer: Mana Vault.", result, StringComparison.Ordinal);
        Assert.DoesNotContain("B5: no cap", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_TargetDisallowsTwoCardCombos_ListsEveryPairAndZeroGameChangerLimit(string platformName)
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Thassa's Oracle", "Demonic Consultation", "Tainted Pact"],
            CommanderComboEvidence.FromPairs(
            [
                new CommanderTwoCardCombo("Thassa's Oracle", "Demonic Consultation"),
                new CommanderTwoCardCombo("Thassa's Oracle", "Tainted Pact"),
            ]),
            targetTier: 2);

        var result = Build(platformName, assessment);

        Assert.Contains("- Run no Game Changers.", result, StringComparison.Ordinal);
        Assert.Contains("- Cut Thassa's Oracle or Demonic Consultation: breaks a two-card win combo.", result, StringComparison.Ordinal);
        Assert.Contains("- Cut Thassa's Oracle or Tainted Pact: breaks a two-card win combo.", result, StringComparison.Ordinal);
        Assert.DoesNotContain("Break every identified two-card win combo.", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ChatGPT")]
    [InlineData("Claude")]
    [InlineData("Gemini")]
    public void Build_UndeclaredExtraTurnCards_AppearAsReviewEvidenceOnly(string platformName)
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Armageddon", "Time Warp", "Walk the Aeons"], CommanderComboEvidence.CheckedNone, targetTier: 4);

        var result = Build(platformName, assessment);

        Assert.Contains("Extra-turn cards for review: Time Warp; Walk the Aeons", result, StringComparison.Ordinal);
        Assert.DoesNotContain("Declared multi-extra-turn plan", result, StringComparison.Ordinal);
        Assert.DoesNotContain("Remove the multi-extra-turn plan", result, StringComparison.Ordinal);
        Assert.Single(assessment.TargetReasons);
    }
}
