using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises colored, generic, alternate, and flexible mana payments.</summary>
public sealed class ManaPaymentTests
{
    /// <summary>Verifies that a source offering two colors still supplies only one pip.</summary>
    [Fact]
    public void DualSourcePaysOnlyOnePip()
    {
        Assert.Null(Pay("{W}{U}", new Mana(ManaColor.White | ManaColor.Blue, 1)));
        Assert.Null(Pay("{W}{U}", new Mana(ManaColor.White, 1), new Mana(ManaColor.White, 1)));
    }

    /// <summary>Verifies that the solver revisits a hybrid assignment to preserve a mandatory color.</summary>
    [Fact]
    public void HybridBacktracksWhenItTakesTheOnlySourceOfTheNextColor()
    {
        Mana white = new(ManaColor.White, 1);
        Mana blue = new(ManaColor.Blue, 1);
        Assert.Equal(new[] { 1 }, Pay("{W/U}", white));
        Assert.Equal(new[] { 1 }, Pay("{W/U}", blue));
        Assert.Null(Pay("{W/U}", new Mana(ManaColor.Red, 1)));
        Assert.Equal(new[] { 1, 1 }, Pay("{W/U}{W}", white, blue));
    }

    /// <summary>Verifies the distinct colorless requirement and colorless mana's eligibility for generic costs.</summary>
    [Fact]
    public void ColorlessIsRequiredForColorlessPipsAndCanPayGeneric()
    {
        Mana ring = new(ManaColor.Colorless, 2);
        Assert.Null(Pay("{C}", new Mana(ManaColor.White, 1)));
        Assert.Equal(new[] { 2 }, Pay("{2}", ring));
        Assert.Equal(new[] { 2 }, Pay("{1}{C}", ring));
        Assert.Equal(new[] { 2 }, Pay("{C}{C}", ring));
        Assert.Null(Pay("{U}", ring));
    }

    /// <summary>Verifies that generic payment uses the least flexible mana first and reports the amount used.</summary>
    [Fact]
    public void GenericSpendsLeastFlexibleSourcesAndReportsPartialUse()
    {
        Mana dual = new(ManaColor.White | ManaColor.Blue, 1);
        Mana ring = new(ManaColor.Colorless, 2);
        Assert.Equal(new[] { 0, 1 }, Pay("{1}", dual, ring));
    }

    /// <summary>Verifies both ways of paying a two-brid symbol.</summary>
    [Fact]
    public void TwoBridCanUseItsColorOrTwoGeneric()
    {
        Assert.Equal(new[] { 1 }, Pay("{2/W}", new Mana(ManaColor.White, 1)));
        Assert.Equal(new[] { 2 }, Pay("{2/W}", new Mana(ManaColor.Green, 2)));
        Assert.Null(Pay("{2/W}", new Mana(ManaColor.Green, 1)));
        Assert.Equal(new[] { 1, 2 }, Pay("{2/W}{W}", new Mana(ManaColor.White, 1), new Mana(ManaColor.Green, 2)));
    }

    /// <summary>Verifies the default X value and the life alternative for Phyrexian mana.</summary>
    [Fact]
    public void XIsZeroAndPhyrexianManaCostsLife()
    {
        Cost cost = GoldfishCostParser.Parse("{X}{G/P}");
        Assert.Equal(2, cost.Life);
        Assert.Null(Pay([], cost, life: 1));
        Assert.Empty(Pay([], cost, life: 3)!);
        Assert.Empty(Pay("{0}")!);
    }

    /// <summary>Verifies that the parsed cost retains the presence of X for later payment decisions.</summary>
    [Fact]
    public void CostParserRecordsWhetherCostContainsX()
    {
        Assert.True(GoldfishCostParser.Parse("{X}{G}").HasX);
        Assert.False(GoldfishCostParser.Parse("{2}{G}").HasX);
    }

    // Each result element is the number of units spent from the corresponding source.
    /// <summary>Returns the spent amounts for a successful payment using the supplied life budget.</summary>
    private static int[]? Pay(ReadOnlySpan<Mana> sources, Cost cost, int life = 0)
    {
        Span<int> spent = sources.Length <= 128 ? stackalloc int[sources.Length] : new int[sources.Length];
        return ManaPayment.TryPay(sources, cost, spent, life) ? spent.ToArray() : null;
    }

    /// <summary>Parses the textual cost and attempts payment with the supplied sources.</summary>
    private static int[]? Pay(string cost, params Mana[] sources) =>
        Pay(sources, GoldfishCostParser.Parse(cost));
}
