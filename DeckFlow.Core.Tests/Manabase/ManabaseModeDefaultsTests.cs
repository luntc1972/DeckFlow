using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.Manabase;

public sealed class ManabaseModeDefaultsTests
{
    [Theory]
    [InlineData(ManabaseMode.Cedh, 5)]
    [InlineData(ManabaseMode.Focused, 3)]
    [InlineData(ManabaseMode.Casual, 2)]
    public void GetFallbackTier_ReturnsDefaultForMode(ManabaseMode mode, int tier)
    {
        Assert.Equal(tier, ManabaseModeDefaults.GetFallbackTier(mode));
    }
}
