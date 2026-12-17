using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.Manabase;

public sealed class ManabaseBaselineRowMapperTests
{
    [Theory]
    [InlineData(1, false, 2, false)]
    [InlineData(1, true, 2, false)]
    [InlineData(2, false, 2, false)]
    [InlineData(2, true, 2, false)]
    [InlineData(3, false, 3, true)]
    [InlineData(3, true, 3, true)]
    [InlineData(4, false, 4, true)]
    [InlineData(4, true, 4, true)]
    [InlineData(5, false, 4, true)]
    [InlineData(5, true, 5, false)]
    public void Map_OldScale_UsesCompatibleRow(int tier, bool cedhIntent, int row, bool approximate)
    {
        Assert.Equal((row, approximate), ManabaseBaselineRowMapper.Map(tier, cedhIntent, ManabaseBaselineScale.Old));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Map_December2026Scale_UsesExactTier(int tier)
    {
        Assert.Equal((tier, false), ManabaseBaselineRowMapper.Map(tier, false, ManabaseBaselineScale.December2026));
        Assert.Equal((tier, false), ManabaseBaselineRowMapper.Map(tier, true, ManabaseBaselineScale.December2026));
    }
}
