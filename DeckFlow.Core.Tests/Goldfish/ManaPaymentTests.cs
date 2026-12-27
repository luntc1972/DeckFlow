using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class ManaPaymentTests
{
    [Fact]
    public void DualSourcePaysOnlyOnePip()
    {
        Assert.Null(Pay("{W}{U}", new Mana(ManaColor.White | ManaColor.Blue, 1)));
        Assert.Null(Pay("{W}{U}", new Mana(ManaColor.White, 1), new Mana(ManaColor.White, 1)));
    }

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

    [Fact]
    public void GenericSpendsLeastFlexibleSourcesAndReportsPartialUse()
    {
        Mana dual = new(ManaColor.White | ManaColor.Blue, 1);
        Mana ring = new(ManaColor.Colorless, 2);
        Assert.Equal(new[] { 0, 1 }, Pay("{1}", dual, ring));
    }

    [Fact]
    public void TwoBridCanUseItsColorOrTwoGeneric()
    {
        Assert.Equal(new[] { 1 }, Pay("{2/W}", new Mana(ManaColor.White, 1)));
        Assert.Equal(new[] { 2 }, Pay("{2/W}", new Mana(ManaColor.Green, 2)));
        Assert.Null(Pay("{2/W}", new Mana(ManaColor.Green, 1)));
        Assert.Equal(new[] { 1, 2 }, Pay("{2/W}{W}", new Mana(ManaColor.White, 1), new Mana(ManaColor.Green, 2)));
    }

    [Fact]
    public void XIsZeroAndPhyrexianManaCostsLife()
    {
        Cost cost = GoldfishCostParser.Parse("{X}{G/P}");
        Assert.Equal(2, cost.Life);
        Assert.Null(Pay([], cost, life: 1));
        Assert.Empty(Pay([], cost, life: 3)!);
        Assert.Empty(Pay("{0}")!);
    }

    [Fact]
    public void CostParserRecordsWhetherCostContainsX()
    {
        Assert.True(GoldfishCostParser.Parse("{X}{G}").HasX);
        Assert.False(GoldfishCostParser.Parse("{2}{G}").HasX);
    }

    // Each result element is the number of units spent from the corresponding source.
    private static int[]? Pay(ReadOnlySpan<Mana> sources, Cost cost, int life = 0)
    {
        Span<int> spent = sources.Length <= 128 ? stackalloc int[sources.Length] : new int[sources.Length];
        return ManaPayment.TryPay(sources, cost, spent, life) ? spent.ToArray() : null;
    }

    private static int[]? Pay(string cost, params Mana[] sources) =>
        Pay(sources, GoldfishCostParser.Parse(cost));
}
