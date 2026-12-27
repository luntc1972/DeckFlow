using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Tests.Goldfish.Swaps;

public sealed class ApproximateRangeTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 5)]
    public void SavedRangeReplacesBaseOnNamedCommanderOnly(bool high, int amount)
    {
        var commander = Approximate("Commander", new(2, null, 1, .5m, 1, 5));
        var libraryCard = commander with { Name = "Library" };
        var deck = Deck(commander, libraryCard);

        var shifted = ApproximateRange.Shift(deck, new HashSet<string> { "commander" }, high);
        var effect = Assert.Single(Assert.Single(shifted.Commanders).Effects);
        Assert.Equal(amount, effect.Amount);
        Assert.Equal((decimal)amount, effect.Approximation!.Base);
        Assert.Equal(1m, effect.Approximation.PerInput);
        Assert.Equal(.5m, effect.Approximation.Chance);
        Assert.Same(libraryCard, shifted.Library[0]);
    }

    [Theory]
    [InlineData(false, .8, .4)]
    [InlineData(true, .4, .6)]
    [InlineData(true, .8, 1)]
    public void MissingRangeScalesChanceAndCapsAtOne(bool high, double chance, double expected)
    {
        var card = Approximate("Draw", new(2, null, 1, (decimal)chance, null, null));
        var effect = ShiftLibrary(card, high);
        Assert.Equal((decimal)expected, effect.Approximation!.Chance);
        Assert.Equal(2m, effect.Approximation.Base);
        Assert.Equal(1m, effect.Approximation.PerInput);
        Assert.Equal(2, effect.Amount);
    }

    [Theory]
    [InlineData(false, 1, .5)]
    [InlineData(true, 3, 1.5)]
    public void MissingRangeScalesBaseAndPerInput(bool high, int amount, double perInput)
    {
        var effect = ShiftLibrary(Approximate("Draw", new(2, null, 1, 1, null, null)), high);
        Assert.Equal(amount, effect.Amount);
        Assert.Equal((decimal)amount, effect.Approximation!.Base);
        Assert.Equal((decimal)perInput, effect.Approximation.PerInput);
        Assert.Equal(1m, effect.Approximation.Chance);
    }

    [Fact]
    public void DeckIsUnchangedWhenNoNamedCardIsApproximate()
    {
        var deck = Deck(new() { Name = "Commander" }, Approximate("Draw", new(2, null, 0, 1, null, null)), new() { Name = "Exact" });
        Assert.Same(deck, ApproximateRange.Shift(deck, new HashSet<string> { "Exact" }, true));
    }

    private static Effect ShiftLibrary(GoldfishCard card, bool high)
    {
        var shifted = ApproximateRange.Shift(Deck(new() { Name = "Commander" }, card), new HashSet<string> { card.Name }, high);
        return Assert.Single(shifted.Library[0].Effects);
    }

    private static GoldfishDeck Deck(GoldfishCard commander, params GoldfishCard[] library) =>
        new([commander], [.. library, .. Enumerable.Repeat(new GoldfishCard { Name = "Filler" }, 60 - library.Length)], []);

    private static GoldfishCard Approximate(string name, GoldfishApproximation approximation) =>
        new()
        {
            Name = name,
            Lines = [new("Draw cards.", GoldfishLineStatus.Approximate)],
            Effects = [new(EffectKind.Draw, Trigger.Resolution, 2) { Approximation = approximation }]
        };
}
