using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Xunit;
using DeckFlow.Core.Analysis.Comparison;

namespace DeckFlow.Web.Tests;

public sealed class DeckComparisonStatTableBuilderTests
{
    [Fact]
    public void Build_TwoDecks_ReturnsTwentyRowsInFixedOrderWithExactLabels()
    {
        var table = Build(new(), new());
        Assert.Equal(new[]
        {
            "Cards (main deck)", "Lands", "Ramp", "Fast mana", "Draw", "Tutors",
            "Counterspells", "Spot removal", "Board wipes", "Protection", "Recursion",
            "Closing power", "Combos", "Creatures", "Avg MV (nonland)", "MV 0-1 (nonland)",
            "MV 2", "MV 3", "MV 4", "MV 5+"
        }, table.Rows.Select(row => row.Label));
    }

    [Fact]
    public void Build_DistinctStats_MapsEveryFieldToItsLabel()
    {
        var table = Build(
            new(
                Cards: 1, Lands: 2, Ramp: 3,
                FastMana: 4, Draw: 5, Tutors: 6,
                Counterspells: 7, SpotRemoval: 8, Wipes: 9,
                Protection: 10, Recursion: 11, ClosingPower: 12,
                Combos: 13, Creatures: 14, AverageManaValue: 1.25m,
                CurveZeroToOneNonland: 16, CurveTwo: 17, CurveThree: 18,
                CurveFour: 19, CurveFivePlus: 20),
            new(
                Cards: 21, Lands: 22, Ramp: 23,
                FastMana: 24, Draw: 25, Tutors: 26,
                Counterspells: 27, SpotRemoval: 28, Wipes: 29,
                Protection: 30, Recursion: 31, ClosingPower: 32,
                Combos: 33, Creatures: 34, AverageManaValue: 3.75m,
                CurveZeroToOneNonland: 36, CurveTwo: 37, CurveThree: 38,
                CurveFour: 39, CurveFivePlus: 40));

        var expected = new (string Label, string DeckA, string DeckB)[]
        {
            ("Cards (main deck)", "1", "21"),
            ("Lands", "2", "22"),
            ("Ramp", "3", "23"),
            ("Fast mana", "4", "24"),
            ("Draw", "5", "25"),
            ("Tutors", "6", "26"),
            ("Counterspells", "7", "27"),
            ("Spot removal", "8", "28"),
            ("Board wipes", "9", "29"),
            ("Protection", "10", "30"),
            ("Recursion", "11", "31"),
            ("Closing power", "12", "32"),
            ("Combos", "13", "33"),
            ("Creatures", "14", "34"),
            ("Avg MV (nonland)", "1.25", "3.75"),
            ("MV 0-1 (nonland)", "16", "36"),
            ("MV 2", "17", "37"),
            ("MV 3", "18", "38"),
            ("MV 4", "19", "39"),
            ("MV 5+", "20", "40"),
        };
        Assert.Equal(expected.Length, table.Rows.Count);
        foreach (var (label, deckA, deckB) in expected)
        {
            var row = Assert.Single(table.Rows, row => row.Label == label);
            Assert.Equal(deckA, row.DeckAValue);
            Assert.Equal(deckB, row.DeckBValue);
        }
    }

    [Theory]
    [InlineData(15, 17, "+2")]
    [InlineData(17, 15, "-2")]
    [InlineData(15, 15, "0")]
    public void Build_DeltaIsDeckBMinusDeckA_SignedFormatting(int a, int b, string delta)
    {
        var table = Build(new(Cards: a), new(Cards: b));
        Assert.Contains(new DeckComparisonStatRow("Cards (main deck)", a.ToString(), b.ToString(), delta), table.Rows);
    }

    [Fact]
    public void Build_AverageManaValue_FormatsTwoDecimalsAndSignedDelta()
    {
        Assert.Contains(new DeckComparisonStatRow("Avg MV (nonland)", "2.00", "2.25", "+0.25"),
            Build(new(AverageManaValue: 2m), new(AverageManaValue: 2.25m)).Rows);
        Assert.Contains(new DeckComparisonStatRow("Avg MV (nonland)", "2.25", "2.00", "-0.25"),
            Build(new(AverageManaValue: 2.25m), new(AverageManaValue: 2m)).Rows);
        Assert.Contains(new DeckComparisonStatRow("Avg MV (nonland)", "2.00", "2.00", "0.00"),
            Build(new(AverageManaValue: 2m), new(AverageManaValue: 2m)).Rows);
    }

    [Fact]
    public void Build_ZeroCounts_EmitsAllCurveRows()
    {
        var table = Build(new(), new());
        foreach (var label in new[] { "MV 0-1 (nonland)", "MV 2", "MV 3", "MV 4", "MV 5+" })
        {
            Assert.Contains(new DeckComparisonStatRow(label, "0", "0", "0"), table.Rows);
        }
    }

    [Fact]
    public void Build_NoInteractionRow()
    {
        Assert.DoesNotContain(Build(new(), new()).Rows, row => row.Label == "Interaction");
    }

    [Fact]
    public void Build_DeckLabels_CopiedToTable()
    {
        var table = Build(new(), new());
        Assert.Equal("Deck Alpha", table.DeckALabel);
        Assert.Equal("Deck Beta", table.DeckBLabel);
    }

    private static DeckComparisonStatTable Build(DeckComparisonDeckStats a, DeckComparisonDeckStats b)
        => DeckComparisonStatTableBuilder.Build("Deck Alpha", a, "Deck Beta", b);
}
