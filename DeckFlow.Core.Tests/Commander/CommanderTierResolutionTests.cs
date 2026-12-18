using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Tests.Commander;

public sealed class CommanderTierResolutionTests
{
    private readonly CommanderTierReferenceParser _parser = new(CommanderRuleset.LoadEmbedded());

    [Fact]
    public void TryResolveTier_ValidNumberAndDifferentName_ResolvesNumber()
    {
        Assert.True(_parser.TryResolveTier(3, "Battlecruiser", out var tier));
        Assert.Equal(3, tier!.Number);
    }

    [Theory]
    [InlineData("Clash", 3)]
    [InlineData("Upgraded", 3)]
    [InlineData("  High-Power  ", 4)]
    public void TryResolveTier_NullNumberAndValidName_ResolvesName(string name, int expectedNumber)
    {
        Assert.True(_parser.TryResolveTier(null, name, out var tier));
        Assert.Equal(expectedNumber, tier!.Number);
    }

    [Theory]
    [InlineData(6, "Clash")]
    [InlineData(null, null)]
    public void TryResolveTier_UnmatchedNumberOrMissingReference_ReturnsFalse(int? number, string? name)
    {
        Assert.False(_parser.TryResolveTier(number, name, out var tier));
        Assert.Null(tier);
    }
}
