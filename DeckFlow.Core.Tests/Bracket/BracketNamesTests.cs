using DeckFlow.Core.Bracket;
using DeckFlow.Core.Commander;
using Xunit;

namespace DeckFlow.Core.Tests.Bracket;

public sealed class BracketNamesTests
{
    [Fact]
    public void Options_EmbeddedRuleset_ListsFiveNumberedTierLabelsInOrder()
    {
        CommanderRuleset ruleset = CommanderRuleset.LoadEmbedded();
        (int Value, string Label)[] expected = Enumerable.Range(1, 5)
            .Select(number => (number, FormattableString.Invariant($"B{number} {ruleset.GetTier(number).Name}")))
            .ToArray();

        Assert.Equal(expected, BracketNames.Options);
    }

    [Theory]
    [InlineData(1, "B1 Exhibition")]
    [InlineData(2, "B2 Battlecruiser")]
    [InlineData(3, "B3 Clash")]
    [InlineData(4, "B4 High-Power")]
    [InlineData(5, "B5 Unlimited")]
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
    [InlineData(2, "Battlecruiser")]
    [InlineData(3, "Clash")]
    [InlineData(4, "High-Power")]
    [InlineData(5, "Unlimited")]
    public void Name_KnownBracket_ReturnsTierName(int bracket, string expected)
    {
        Assert.Equal(expected, BracketNames.Name(bracket));
    }

    [Fact]
    public void Name_TierFour_ReturnsEmbeddedRulesetTierName()
    {
        CommanderRuleset ruleset = CommanderRuleset.LoadEmbedded();

        Assert.Equal(ruleset.GetTier(4).Name, BracketNames.Name(4));
    }

    [Theory]
    [InlineData(0, "B0")]
    [InlineData(6, "B6")]
    [InlineData(9, "B9")]
    public void Name_OutOfRange_FallsBackToNumberedLabel(int bracket, string expected)
    {
        Assert.Equal(expected, BracketNames.Name(bracket));
    }
}
