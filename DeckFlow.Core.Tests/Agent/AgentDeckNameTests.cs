using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises the shared rule for deck names.</summary>
public sealed class AgentDeckNameTests
{
    /// <summary>Lowercases the names accepted by the rulings command.</summary>
    [Theory]
    [InlineData("X", "x")]
    [InlineData("Fourth-Doctor", "fourth-doctor")]
    public void Normalize_UppercaseName_ReturnsValidLowercaseName(string input, string expected)
    {
        Assert.False(AgentDeckName.IsValid(input));

        var normalized = AgentDeckName.Normalize(input);

        Assert.Equal(expected, normalized);
        Assert.True(AgentDeckName.IsValid(normalized));
    }

    /// <summary>Accepts normalized names through the maximum length.</summary>
    [Theory]
    [InlineData("x")]
    [InlineData("deck-42")]
    [InlineData("first-deck")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void IsValid_NormalizedNameWithinLimit_ReturnsTrue(string deckName)
    {
        Assert.True(AgentDeckName.IsValid(deckName));
    }

    /// <summary>Refuses invalid names even after lowercasing.</summary>
    [Theory]
    [InlineData("fourth doctor")]
    [InlineData("bad_name")]
    [InlineData("-x")]
    [InlineData("x-")]
    [InlineData("x--y")]
    [InlineData("")]
    [InlineData(" x")]
    [InlineData("x\n")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void IsValid_InvalidName_ReturnsFalse(string deckName)
    {
        Assert.False(AgentDeckName.IsValid(deckName));
        Assert.False(AgentDeckName.IsValid(AgentDeckName.Normalize(deckName)));
    }
}
