using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Xunit;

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
