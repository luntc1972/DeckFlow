using System.Collections.Generic;

using DeckFlow.Core.Manabase;

using Xunit;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Validates the pure ramp/draw slot-budget calculator built on the advisory bucket counts.
/// </summary>
public sealed class ManabaseRampDrawBudgetTests
{
    private static SpellRequirement Spell(string name, int manaValue, bool isCommander = false, bool isManaSource = false) => new()
    {
        Name = name,
        ManaValue = manaValue,
        Pips = new Dictionary<ManaColor, int>(),
        IsCommander = isCommander,
        IsManaSource = isManaSource,
    };

    private static ManabaseDeck Deck(
        double rampCount,
        double drawCount,
        int overlapCount,
        params SpellRequirement[] spells) => new()
        {
            TotalCards = 100,
            CommanderCount = 1,
            Sources = new List<ManaSource>(),
            Spells = spells,
            AverageManaValue = 3.0,
            RampPieceCount = rampCount,
            DrawPieceCount = drawCount,
            RampDrawBothCount = overlapCount,
        };

    [Theory]
    [InlineData(2, 8)]
    [InlineData(3, 10)]
    [InlineData(4, 12)]
    [InlineData(6, 14)]
    [InlineData(8, 14)]
    public void Calculate_DrawBandIsTenToTwelveForEveryThreshold(int manaValue, int targetRamp)
    {
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(targetRamp, 10, 0, Spell("Commander", manaValue, isCommander: true)));

        Assert.Equal(10, budget.TargetDrawMin);
        Assert.Equal(12, budget.TargetDrawMax);
        Assert.Equal(targetRamp, budget.TargetRamp);
    }

    [Fact]
    public void Calculate_DrawAboveBand_IsDrawHeavyAndNotBalanced()
    {
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(12, 12.5, 0, Spell("Commander", 4, isCommander: true)));

        Assert.True(budget.IsDrawHeavy);
        Assert.False(budget.IsDrawLight);
        Assert.Equal(0, budget.DrawShort);
        Assert.False(budget.IsBalanced);
    }

    [Fact]
    public void Calculate_DrawJustBelowBand_ShortByOne()
    {
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(12, 9.5, 0, Spell("Commander", 4, isCommander: true)));

        Assert.True(budget.IsDrawLight);
        Assert.Equal(1, budget.DrawShort);
        Assert.False(budget.IsDrawHeavy);
    }

    [Fact]
    public void Calculate_DrawExactlyAtBandFloor_IsNotLight()
    {
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(12, 10, 0, Spell("Commander", 4, isCommander: true)));

        Assert.False(budget.IsDrawLight);
        Assert.True(budget.IsBalanced);
    }

    [Fact]
    public void Calculate_MvThreeCommanderWithTenDraw_IsNotDrawLight()
    {
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(10, 10, 0, Spell("Commander", 3, isCommander: true)));

        Assert.False(budget.IsDrawLight);
        Assert.False(budget.IsDrawHeavy);
        Assert.Equal(0, budget.DrawShort);
        Assert.True(budget.IsBalanced);
    }

    [Fact]
    public void Calculate_AnimatedArmyShape_DrawShortMeasuredFromBandFloor()
    {
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(22.5, 7.5, 3, Spell("Bello", 3, isCommander: true)));

        Assert.True(budget.IsDrawLight);
        Assert.Equal(3, budget.DrawShort);
        Assert.True(budget.IsRampHeavy);
    }

    [Fact]
    public void Calculate_UsesHighestCommanderManaValueAsThreshold()
    {
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(
                rampCount: 13,
                drawCount: 11,
                overlapCount: 0,
                Spell("Partner One", 3, isCommander: true),
                Spell("Partner Two", 5, isCommander: true),
                Spell("Spell", 2)));

        Assert.Equal(13.0, budget.RampCount);
        Assert.Equal(11.0, budget.DrawCount);
        Assert.Equal(0, budget.OverlapCount);
        Assert.Equal(5.0, budget.Threshold);
        Assert.Equal(ManabaseRampDrawThresholdSource.CommanderManaValue, budget.ThresholdSource);
        Assert.Equal(13, budget.TargetRamp);
        Assert.Equal(10, budget.TargetDrawMin);
        Assert.Equal(12, budget.TargetDrawMax);
        Assert.True(budget.IsBalanced);
    }

    [Fact]
    public void Calculate_UsesCurveProxyWhenNoCommanderExists()
    {
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(
                rampCount: 12,
                drawCount: 12,
                overlapCount: 1,
                Spell("One A", 1),
                Spell("One B", 1),
                Spell("Two A", 2),
                Spell("Two B", 2),
                Spell("Three A", 3),
                Spell("Three B", 3),
                Spell("Four", 4),
                Spell("Six", 6),
                Spell("Mana Rock", 2, isManaSource: true)));

        Assert.Equal(4.0, budget.Threshold);
        Assert.Equal(ManabaseRampDrawThresholdSource.CurveProxy, budget.ThresholdSource);
        Assert.Equal(12, budget.TargetRamp);
        Assert.Equal(10, budget.TargetDrawMin);
        Assert.Equal(12, budget.TargetDrawMax);
        Assert.True(budget.IsBalanced);
    }

    [Theory]
    [InlineData(2.0, 8)]
    [InlineData(3.0, 10)]
    [InlineData(3.5, 11)]
    [InlineData(4.0, 12)]
    [InlineData(5.0, 13)]
    [InlineData(6.0, 14)]
    public void CalculateTargetRamp_InterpolatesCommunityHeuristic(double threshold, int expectedRamp)
    {
        Assert.Equal(expectedRamp, ManabaseRampDrawBudgetCalculator.CalculateTargetRamp(threshold));
    }

    [Fact]
    public void Calculate_WithinDeadband_IsBalanced()
    {
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(
                rampCount: 10,
                drawCount: 12,
                overlapCount: 0,
                Spell("Commander", 4, isCommander: true)));

        Assert.True(budget.IsBalanced);
        Assert.False(budget.IsRampLight);
        Assert.False(budget.IsRampHeavy);
        Assert.False(budget.IsDrawLight);
        Assert.False(budget.IsDrawHeavy);
        Assert.Equal(0, budget.RampShort);
        Assert.Equal(0, budget.DrawShort);
    }

    [Fact]
    public void Calculate_RampLightAndDrawLight_ReportShortages()
    {
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(
                rampCount: 8,
                drawCount: 9,
                overlapCount: 0,
                Spell("Commander", 4, isCommander: true)));

        Assert.False(budget.IsBalanced);
        Assert.True(budget.IsRampLight);
        Assert.False(budget.IsRampHeavy);
        Assert.True(budget.IsDrawLight);
        Assert.Equal(4, budget.RampShort);
        Assert.Equal(1, budget.DrawShort);
    }

    [Fact]
    public void Calculate_RampOnTargetButDrawLight_IsNotBalanced()
    {
        // Regression: ramp on-target (delta 0) but draw below the band minimum must NOT report balanced —
        // otherwise the view shows "split looks balanced" beside the verdict's "Draw looks light"
        // line. Threshold 4 (commander MV) -> target 12 ramp / 10-12 draw band; ramp 12 / draw 8.
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(
                rampCount: 12,
                drawCount: 8,
                overlapCount: 0,
                Spell("Commander", 4, isCommander: true)));

        Assert.False(budget.IsBalanced);
        Assert.False(budget.IsRampLight);
        Assert.False(budget.IsRampHeavy);
        Assert.True(budget.IsDrawLight);
        Assert.Equal(0, budget.RampShort);
        Assert.Equal(2, budget.DrawShort);
    }

    [Fact]
    public void Calculate_RampHeavy_FlagsExcessRamp()
    {
        ManabaseRampDrawBudget budget = ManabaseRampDrawBudgetCalculator.Calculate(
            Deck(
                rampCount: 16,
                drawCount: 8,
                overlapCount: 2,
                Spell("Commander", 4, isCommander: true)));

        Assert.False(budget.IsBalanced);
        Assert.False(budget.IsRampLight);
        Assert.True(budget.IsRampHeavy);
        Assert.True(budget.IsDrawLight);
        Assert.Equal(0, budget.RampShort);
        Assert.Equal(2, budget.DrawShort);
    }

    [Fact]
    public void Classify_InvestigateOnlyCard_CountsTowardDrawBandButNotKarstenCredit()
    {
        var card = new CardFact
        {
            Name = "Clue Setup",
            Quantity = 1,
            ManaValue = 2,
            TypeLine = "Sorcery",
            OracleText = "Investigate.",
        };

        ManabaseDeck deck = ManabaseClassifier.Classify(new[] { card }, isSingleton: true, rampCreditV2: true);

        Assert.Equal(1.0, deck.DrawPieceCount);
        Assert.Equal(0, deck.RampAndDrawUnderThree);
    }
    [Fact]
    public void Classify_Recruit_CountsTowardDrawBandButNotKarstenCredit()
    {
        var card = new CardFact
        {
            Name = "The Queen of Dale",
            Quantity = 1,
            ManaValue = 2,
            TypeLine = "Legendary Creature — Human Noble",
            OracleText = "Whenever an opponent casts their first noncreature spell each turn, you recruit. (Draw a card, then discard a card. If you discarded a nonland card, create a 1/1 white Human Soldier creature token.)",
        };

        ManabaseDeck deck = ManabaseClassifier.Classify(new[] { card }, isSingleton: true, rampCreditV2: true);

        Assert.Equal(0, deck.RampAndDrawUnderThree);
        Assert.Equal(1.0, deck.DrawPieceCount);
    }

    [Theory]
    [InlineData("Connive.")]
    [InlineData("create your choice of a Clue token, a Food token, or a Treasure token")]
    [InlineData("{5}: Shuffle your library, then exile the top card. Until end of turn, you may play that card without paying its mana cost.")]
    [InlineData("Exile the top two cards of your library. Until the end of your next turn, you may play those cards.")]
    public void Classify_CardAdvantageForms_CountTowardDrawBand(string oracle)
    {
        ManabaseDeck deck = ManabaseClassifier.Classify(new[] { AdvantageCard("Advantage", oracle) }, rampCreditV2: true);
        Assert.Equal(1.0, deck.DrawPieceCount);
    }

    [Theory]
    [InlineData("If you would create a Clue, Food, or Treasure token, instead create one of each.")]
    [InlineData("Exile the top card of target opponent's library. You may cast that card this turn.")]
    [InlineData("You may play lands and cast spells from the top of your library.")]
    [InlineData("You may cast a historic spell from the top of your library.")]
    [InlineData("Cascade (When you cast this spell, exile cards from the top of your library until you exile a nonland card that costs less. You may cast it without paying its mana cost.)")]
    [InlineData("Shuffle target opponent's library, then exile the top card. You may cast that card this turn.")]
    [InlineData("Destroy target creature or planeswalker. Its controller investigates.")]
    public void Classify_NonDrawLookalikes_DoNotCountTowardDrawBand(string oracle)
    {
        ManabaseDeck deck = ManabaseClassifier.Classify(new[] { AdvantageCard("Lookalike", oracle) }, rampCreditV2: true);
        Assert.Equal(0.0, deck.DrawPieceCount);
    }

    [Fact]
    public void Classify_ImpulseAndClueTwoDrops_DoNotEarnKarstenCredit()
    {
        ManabaseDeck deck = ManabaseClassifier.Classify(new[]
        {
            AdvantageCard("Light Up the Stage", "Exile the top two cards of your library. Until the end of your next turn, you may play those cards."),
            AdvantageCard("Clue-maker", "Create a Clue token."),
        }, rampCreditV2: true);
        Assert.Equal(0, deck.RampAndDrawUnderThree);
    }

    private static CardFact AdvantageCard(string name, string oracle) => new()
    {
        Name = name,
        Quantity = 1,
        ManaValue = 2,
        TypeLine = "Sorcery",
        OracleText = oracle,
    };
}
