using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class HaliyaReadingTests
{
    /// <summary>The simulator already plays Haliya's conditional draw in both game modes.</summary>
    [Fact]
    public void Apply_HaliyaEndStepDraw_RefusesReading()
    {
        const string name = "Haliya, Guided by Light";
        const string line = "At the beginning of your end step, draw a card if you've gained 3 or more life this turn.";
        var deck = Profile(Card(name, "Legendary Creature — Human Soldier", line, "{2}{W}", 3));
        var haliya = Assert.Single(deck.Library, card => card.Name == name);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(haliya.Lines).Status);
        var reading = GoldfishReadingReader.Read($$"""
            [{"card":"{{name}}","line":"{{line}}","outcome":"effects","effects":[{"kind":"draw","trigger":"endStep","amount":1}]}]
            """);
        Assert.Empty(reading.Errors);

        var applied = GoldfishReadingApplicator.Apply(deck, reading);

        Assert.Contains("Found 0.", Assert.Single(applied.Warnings));
        Assert.Empty(applied.AppliedReadings);
        Assert.Same(deck, applied.Deck);
    }
}
