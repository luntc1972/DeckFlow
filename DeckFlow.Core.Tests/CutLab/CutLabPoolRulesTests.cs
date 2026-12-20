using DeckFlow.Core.CutLab;

namespace DeckFlow.Core.Tests.CutLab;

/// <summary>Tests the host-neutral Cut Lab pool counting and inclusive size bounds.</summary>
public sealed class CutLabPoolRulesTests
{
    /// <summary>Verifies the commander is excluded from every board, case-insensitively.</summary>
    [Fact]
    public void Count_CommanderOnEveryBoard_ExcludesEveryCopy()
    {
        var counts = CutLabPoolRules.Count(
            [
                ("Commander", "commander", 1),
                ("COMMANDER", "mainboard", 1),
                ("commander", "sideboard", 2),
                ("CoMmAnDeR", "maybeboard", 3),
                ("Main card", "mainboard", 5),
                ("Side card", "sideboard", 1),
                ("Maybe card", "maybeboard", 1),
            ],
            ["commander"]);

        Assert.Equal(new CutLabPoolCounts(5, 1, 1), counts);
    }

    /// <summary>Verifies board names route case-insensitively and unknown boards count as mainboard.</summary>
    [Theory]
    [InlineData("SIDEBOARD", 0, 4, 0)]
    [InlineData("Sideboard", 0, 4, 0)]
    [InlineData("MayBeBoard", 0, 0, 4)]
    [InlineData("maybeboard", 0, 0, 4)]
    [InlineData("mainboard", 4, 0, 0)]
    [InlineData("commander", 4, 0, 0)]
    [InlineData("tokens", 4, 0, 0)]
    [InlineData("", 4, 0, 0)]
    public void Count_BoardName_RoutesToExpectedBucket(string board, int main, int side, int maybe)
    {
        var counts = CutLabPoolRules.Count([("Card", board, 4)], []);

        Assert.Equal(new CutLabPoolCounts(main, side, maybe), counts);
    }

    /// <summary>Verifies an unselected commander-board entry is counted as mainboard.</summary>
    [Fact]
    public void Count_UnselectedCommanderEntry_CountsAsMainboard()
    {
        var counts = CutLabPoolRules.Count([("Flagged", "commander", 1)], ["Someone else"]);

        Assert.Equal(1, counts.MainboardCount);
    }

    /// <summary>Verifies an empty pool counts as zero on every board.</summary>
    [Fact]
    public void Count_EmptyPool_ReturnsZeros()
    {
        Assert.Equal(new CutLabPoolCounts(0, 0, 0), CutLabPoolRules.Count([], []));
    }

    /// <summary>Verifies the limits are inclusive at both ends.</summary>
    [Theory]
    [InlineData(100, false)]
    [InlineData(101, true)]
    [InlineData(150, true)]
    [InlineData(151, false)]
    public void IsWithinBounds_Quantity_IsInclusive(int quantity, bool expected)
    {
        Assert.Equal(expected, CutLabPoolRules.IsWithinBounds(quantity));
    }

    /// <summary>Verifies the published limits are 101 and 150.</summary>
    [Fact]
    public void Limits_AreOneHundredOneAndOneHundredFifty()
    {
        Assert.Equal(101, CutLabPoolRules.MinPoolCards);
        Assert.Equal(150, CutLabPoolRules.MaxPoolCards);
    }
}
