using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.Manabase;

public sealed class ManabaseWordingTests
{
    [Theory]
    [InlineData(2, "B2 Core")]
    [InlineData(3, "B3 Upgraded")]
    [InlineData(4, "B4 Optimized")]
    [InlineData(5, "B5 cEDH")]
    [InlineData(1, "B1 Exhibition")]
    [InlineData(6, "B6")]
    public void BracketLabel_UsesNumberAndName(int bracket, string expected)
    {
        Assert.Equal(expected, ManabaseWording.BracketLabel(bracket));
    }
}
