using DeckFlow.Core.Bracket;
using Xunit;

namespace DeckFlow.Core.Tests.Bracket;

public sealed class BracketNamesTests
{
    [Fact]
    public void Options_ListsFiveBracketsInOrder()
    {
        (int Value, string Label)[] expected =
        [
            (1, "B1 Exhibition"),
            (2, "B2 Core"),
            (3, "B3 Upgraded"),
            (4, "B4 Optimized"),
            (5, "B5 cEDH"),
        ];

        Assert.Equal(expected, BracketNames.Options);
    }

    [Theory]
    [InlineData(1, "B1 Exhibition")]
    [InlineData(2, "B2 Core")]
    [InlineData(3, "B3 Upgraded")]
    [InlineData(4, "B4 Optimized")]
    [InlineData(5, "B5 cEDH")]
    public void Label_KnownBracket_ReturnsNumberAndName(int bracket, string expected)
    {
        Assert.Equal(expected, BracketNames.Label(bracket));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-1)]
    public void Label_NullOrOutOfRange_ReturnsNull(int? bracket)
    {
        Assert.Null(BracketNames.Label(bracket));
    }

    [Theory]
    [InlineData(1, "Exhibition")]
    [InlineData(2, "Core")]
    [InlineData(3, "Upgraded")]
    [InlineData(4, "Optimized")]
    [InlineData(5, "cEDH")]
    public void Name_KnownBracket_ReturnsTierName(int bracket, string expected)
    {
        Assert.Equal(expected, BracketNames.Name(bracket));
    }

    [Theory]
    [InlineData(0, "B0")]
    [InlineData(6, "B6")]
    public void Name_OutOfRange_FallsBackToNumberedLabel(int bracket, string expected)
    {
        Assert.Equal(expected, BracketNames.Name(bracket));
    }
}
