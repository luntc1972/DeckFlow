using DeckFlow.Core.Commander;
using DeckFlow.Web.Services.PromptBuilders.Bracket;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class BracketClassificationFactsRendererTests
{
    private static CommanderRuleset Ruleset { get; } = new EmbeddedCommanderRulesetProvider().Ruleset;

    [Fact]
    public void Render_ListsGameChangersByCategoryAgainstTierCaps()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Demonic Tutor", "Mana Vault"], CommanderComboEvidence.CheckedNone);

        var actual = BracketClassificationFactsRenderer.Render(assessment, Ruleset);

        Assert.Contains("2 Game Changers (B4: at most 6)", actual, StringComparison.Ordinal);
        Assert.Contains("Tutors: Demonic Tutor", actual, StringComparison.Ordinal);
        Assert.Contains("Permanent Fast Mana: Mana Vault", actual, StringComparison.Ordinal);
        Assert.Contains("1 Permanent Fast Mana Game Changer (B4: at most 3)", actual, StringComparison.Ordinal);
        Assert.Contains("No two-card win combos detected", actual, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_ListsEachTwoCardCombo()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            [],
            CommanderComboEvidence.FromPairs(
            [
                new CommanderTwoCardCombo("Thassa's Oracle", "Demonic Consultation"),
                new CommanderTwoCardCombo("Isochron Scepter", "Dramatic Reversal"),
            ]));

        var actual = BracketClassificationFactsRenderer.Render(assessment, Ruleset);

        Assert.Contains("2-card win combo: Thassa's Oracle + Demonic Consultation", actual, StringComparison.Ordinal);
        Assert.Contains("2-card win combo: Isochron Scepter + Dramatic Reversal", actual, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_DisclosesUnavailableAndProvisional()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate([], CommanderComboEvidence.Unavailable);

        var actual = BracketClassificationFactsRenderer.Render(assessment, Ruleset);

        Assert.Contains("Two-card combo detection unavailable", actual, StringComparison.Ordinal);
        Assert.Contains("Provisional floor", actual, StringComparison.Ordinal);
        Assert.DoesNotContain("No two-card win combos detected", actual, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_ListsMassLandDenialReasonAndExtraTurnReviewEvidence()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Armageddon", "Time Warp", "Temporal Manipulation"], CommanderComboEvidence.CheckedNone);

        var actual = BracketClassificationFactsRenderer.Render(assessment, Ruleset);

        Assert.Contains("Mass land denial (Bracket 5 floor reason): Armageddon", actual, StringComparison.Ordinal);
        Assert.Contains("Extra-turn cards for review: Time Warp; Temporal Manipulation", actual, StringComparison.Ordinal);
        Assert.DoesNotContain("Declared multi-extra-turn plan", actual, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_ListsDeclaredPlanAsFloorReason()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Time Warp"], CommanderComboEvidence.CheckedNone, declaredExtraTurnPlan: true);

        var actual = BracketClassificationFactsRenderer.Render(assessment, Ruleset);

        Assert.Contains("Declared multi-extra-turn plan (Bracket 4 floor reason)", actual, StringComparison.Ordinal);
        Assert.DoesNotContain("Extra-turn cards for review", actual, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_ReviewAndDeclaredExtraTurnAssessments_MatchFullFacts()
    {
        var evaluator = new CommanderEvaluator(Ruleset);
        var reviewAssessment = evaluator.Evaluate(
            ["Braids, Cabal Minion", "Cyclonic Rift", "Time Warp", "Temporal Manipulation"],
            CommanderComboEvidence.Unavailable,
            companionName: "Lutri, the Spellchaser");
        var declaredAssessment = evaluator.Evaluate(
            ["Time Warp"], CommanderComboEvidence.CheckedNone, declaredExtraTurnPlan: true);

        var reviewExpected = string.Join(Environment.NewLine,
        [
            "- 2 Game Changers (B3: at most 3).",
            "  - Disruption: Braids, Cabal Minion; Cyclonic Rift.",
            "- 0 Permanent Fast Mana Game Changers (B3: at most 0).",
            "- Two-card combo detection unavailable.",
            "- No mass land denial detected.",
            "- Extra-turn cards for review: Time Warp; Temporal Manipulation.",
            "- Commander ban finding: Lutri, the Spellchaser (Companion).",
            "- Provisional floor: a complete two-card combo could raise this floor.",
            "- Commander ruleset effective 2026-12-14.",
            string.Empty,
        ]);
        var declaredExpected = string.Join(Environment.NewLine,
        [
            "- 0 Game Changers (B4: at most 6).",
            "- 0 Permanent Fast Mana Game Changers (B4: at most 3).",
            "- No two-card win combos detected.",
            "- No mass land denial detected.",
            "- Declared multi-extra-turn plan (Bracket 4 floor reason).",
            "- Commander ruleset effective 2026-12-14.",
            string.Empty,
        ]);

        Assert.Equal(reviewExpected, BracketClassificationFactsRenderer.Render(reviewAssessment, Ruleset));
        Assert.Equal(declaredExpected, BracketClassificationFactsRenderer.Render(declaredAssessment, Ruleset));
    }

    [Fact]
    public void Render_RejectsNullInputs()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate([], CommanderComboEvidence.CheckedNone);

        Assert.Throws<ArgumentNullException>(() => BracketClassificationFactsRenderer.Render(null!, Ruleset));
        Assert.Throws<ArgumentNullException>(() => BracketClassificationFactsRenderer.Render(assessment, null!));
    }
}
