using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Tests.Goldfish.Swaps;

/// <summary>Verifies how saved ranges and fallback estimates shift approximate card effects during sensitivity runs.</summary>
public sealed class ApproximateRangeTests
{
    /// <summary>Checks that the unfavorable estimate raises self-inflicted life loss while the favorable estimate lowers it.</summary>
    [Theory]
    [InlineData(false, 5, 3, 1.5, .6)]
    [InlineData(true, 1, 1, .5, .2)]
    public void Review05OwnLifeLossReversesSavedAndFallbackDirections(bool high, int rangeAmount,
        int fallbackAmount, double perInput, double chance)
    {
        AssertLifeLossShift(EffectKind.LifeLoss, high, rangeAmount, fallbackAmount, perInput, chance);
    }

    /// <summary>Checks that life loss inflicted on an opponent uses the normal favorable and unfavorable estimate direction.</summary>
    [Theory]
    [InlineData(false, 1, 1, .5, .2)]
    [InlineData(true, 5, 3, 1.5, .6)]
    public void OpponentLifeLossKeepsSavedAndFallbackDirections(bool high, int rangeAmount,
        int fallbackAmount, double perInput, double chance)
    {
        AssertLifeLossShift(EffectKind.OpponentLifeLoss, high, rangeAmount, fallbackAmount, perInput, chance);
    }

    /// <summary>Checks both an explicit saved range and a fallback estimate for the supplied life-loss effect.</summary>
    private static void AssertLifeLossShift(EffectKind kind, bool high, int rangeAmount, int fallbackAmount,
        double perInput, double chance)
    {
        // Applies the selected sensitivity endpoint and returns the shifted effect from the test deck.
        Effect Shift(GoldfishApproximation approximation)
        {
            var card = Approximate("Drain", approximation) with
            {
                Effects = [new(kind, Trigger.Resolution, 2) { Approximation = approximation }]
            };
            return ShiftLibrary(card, high);
        }

        var saved = Shift(new(2, null, 1, .4m, 1, 5));
        var amount = Shift(new(2, null, 1, 1, null, null));
        var probability = Shift(new(2, null, 1, .4m, null, null));

        Assert.Equal(rangeAmount, saved.Amount);
        Assert.Equal((decimal)rangeAmount, saved.Approximation!.Base);
        Assert.Equal(fallbackAmount, amount.Amount);
        Assert.Equal((decimal)fallbackAmount, amount.Approximation!.Base);
        Assert.Equal((decimal)perInput, amount.Approximation.PerInput);
        Assert.Equal((decimal)chance, probability.Approximation!.Chance);
    }

    /// <summary>Verifies that the selected saved endpoint adjusts the named commander and leaves other cards untouched.</summary>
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

    /// <summary>Checks fallback chance scaling and the upper bound of one for a probability.</summary>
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

    /// <summary>Checks that a missing range scales both the base effect and its per-input coefficient.</summary>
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

    /// <summary>Verifies that an exact deck is reused when no named card needs a sensitivity adjustment.</summary>
    [Fact]
    public void DeckIsUnchangedWhenNoNamedCardIsApproximate()
    {
        var deck = Deck(new() { Name = "Commander" }, Approximate("Draw", new(2, null, 0, 1, null, null)), new() { Name = "Exact" });
        Assert.Same(deck, ApproximateRange.Shift(deck, new HashSet<string> { "Exact" }, true));
    }

    /// <summary>Returns the shifted effect of a named library card for the selected estimate direction.</summary>
    private static Effect ShiftLibrary(GoldfishCard card, bool high)
    {
        var shifted = ApproximateRange.Shift(Deck(new() { Name = "Commander" }, card), new HashSet<string> { card.Name }, high);
        return Assert.Single(shifted.Library[0].Effects);
    }

    /// <summary>Builds the test deck from its commander and the supplied library cards.</summary>
    private static GoldfishDeck Deck(GoldfishCard commander, params GoldfishCard[] library) =>
        new([commander], [.. library, .. Enumerable.Repeat(new GoldfishCard { Name = "Filler" }, 60 - library.Length)], []);

    /// <summary>Creates a card with an approximate effect that sensitivity analysis can adjust.</summary>
    private static GoldfishCard Approximate(string name, GoldfishApproximation approximation) =>
        new()
        {
            Name = name,
            Lines = [new("Draw cards.", GoldfishLineStatus.Approximate)],
            Effects = [new(EffectKind.Draw, Trigger.Resolution, 2) { Approximation = approximation }]
        };
}
