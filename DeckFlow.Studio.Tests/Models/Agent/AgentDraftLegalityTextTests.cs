using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Tests.Models.Agent;

public sealed class AgentDraftLegalityTextTests
{
    [Theory]
    [InlineData("commander-not-eligible", "Alpha", 1, "Alpha cannot be a commander.")]
    [InlineData("commander-not-eligible", "Alpha,Beta", 2, "These cannot be commanders: Alpha, Beta.")]
    [InlineData("commander-not-eligible", "Alpha", 2, "These cannot be commanders: Alpha and 1 more.")]
    [InlineData("commander-pair-not-legal", "Alpha,Beta", 2, "Alpha and Beta cannot be paired as commanders.")]
    [InlineData("banned-in-commander", "Alpha,Beta", 4, "Banned in Commander: Alpha, Beta and 2 more.")]
    [InlineData("not-legal-in-commander", "Alpha", 1, "Not legal in Commander: Alpha.")]
    [InlineData("outside-colour-identity", "Alpha", 1, "Outside the commanders' color identity: Alpha.")]
    [InlineData("duplicate-cards", "Alpha", 1, "More than one copy: Alpha.")]
    [InlineData("legality-unchecked", "Alpha", 1, "Legality could not be checked for: Alpha.")]
    [InlineData("future-code", "Alpha", 1, "A legality check flagged 1 card.")]
    [InlineData("future-code", "Alpha", 2, "A legality check flagged 2 cards.")]
    public void Format_DiagnosticCode_ReturnsStudioText(string code, string names, int count, string expected)
    {
        Assert.Equal(expected, AgentDraftLegalityText.Format(new()
        {
            Code = code,
            Cards = names.Split(','),
            Count = count
        }));
    }

    [Fact]
    public void Format_DeckSize_UsesTotal()
    {
        Assert.Equal("This list has 105 cards including commanders. A Commander deck has 100.",
            AgentDraftLegalityText.Format(new() { Code = "deck-size", Cards = [], Count = 0, Total = 105 }));
    }
}
