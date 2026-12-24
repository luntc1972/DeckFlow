using DeckFlow.Studio.Models.Agent;
using Xunit;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks parsing of stored mana costs into accessible symbols.</summary>
public sealed class AgentManaCostTests
{
    /// <summary>Checks each supported symbol and the literal fallback for an unknown token.</summary>
    [Theory]
    [InlineData("0", "neutral", null, "0 generic")]
    [InlineData("1", "neutral", null, "1 generic")]
    [InlineData("15", "neutral", null, "15 generic")]
    [InlineData("1000000", "neutral", null, "1000000 generic")]
    [InlineData("X", "neutral", null, "X")]
    [InlineData("Y", "neutral", null, "Y")]
    [InlineData("Z", "neutral", null, "Z")]
    [InlineData("W", "white", null, "white")]
    [InlineData("U", "blue", null, "blue")]
    [InlineData("B", "black", null, "black")]
    [InlineData("R", "red", null, "red")]
    [InlineData("G", "green", null, "green")]
    [InlineData("C", "neutral", null, "colorless")]
    [InlineData("S", "neutral", null, "snow")]
    [InlineData("W/U", "white", "blue", "white or blue")]
    [InlineData("2/W", "neutral", "white", "2 generic or white")]
    [InlineData("C/W", "neutral", "white", "colorless or white")]
    [InlineData("W/P", "white", "neutral", "white or 2 life")]
    [InlineData("G/U/P", "green", "blue", "green or blue or 2 life")]
    [InlineData("?", "unknown", null, "symbol ?")]
    public void Parse_StoredToken_ReturnsTextFillsAndSpokenWords(
        string token, string firstFill, string? secondFill, string spoken)
    {
        var symbol = Assert.Single(Assert.Single(AgentManaCost.Parse($"{{{token}}}")));

        Assert.Equal(token, symbol.Text);
        Assert.Equal(firstFill, symbol.FirstFill);
        Assert.Equal(secondFill, symbol.SecondFill);
        Assert.Equal(spoken, symbol.SpokenText);
    }

    /// <summary>Checks that only complete tokens produce badges.</summary>
    [Fact]
    public void Parse_TextOutsideBracesAndUnclosedToken_IgnoresBoth()
    {
        var symbol = Assert.Single(Assert.Single(AgentManaCost.Parse("before {G} after {U")));

        Assert.Equal("G", symbol.Text);
    }
}
