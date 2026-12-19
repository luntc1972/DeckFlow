using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.Manabase;

public sealed class ManabaseWordingTests
{
    [Theory]
    [InlineData(2, "B2 Battlecruiser")]
    [InlineData(3, "B3 Clash")]
    [InlineData(4, "B4 High-Power")]
    [InlineData(5, "B5 Unlimited")]
    [InlineData(1, "B1 Exhibition")]
    [InlineData(6, "B6")]
    public void BracketLabel_UsesNumberAndName(int bracket, string expected)
    {
        Assert.Equal(expected, ManabaseWording.BracketLabel(bracket));
    }
}
