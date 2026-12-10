using DeckFlow.Core.Exporting;

namespace DeckFlow.Core.Tests;

public sealed class CommanderIdentityUnionTests
{
    [Fact]
    public void From_TwoPartnerCommanders_ReturnsUnionOfIdentities()
    {
        Assert.True(CommanderIdentityUnion.From([["W"], ["U", "G"]])!.SetEquals(["W", "U", "G"]));
    }

    [Fact]
    public void From_CommanderWithNullIdentity_ReturnsNull()
    {
        Assert.Null(CommanderIdentityUnion.From([["W"], null]));
    }

    [Fact]
    public void From_NoCommanders_ReturnsNull()
    {
        Assert.Null(CommanderIdentityUnion.From([]));
    }

    [Fact]
    public void From_ColorlessCommander_ReturnsEmptySet()
    {
        Assert.Empty(CommanderIdentityUnion.From([[]])!);
    }

    [Fact]
    public void From_LowercaseAndPadded_NormalizesColors()
    {
        Assert.True(CommanderIdentityUnion.From([[" w ", "u", " W"]])!.SetEquals(["W", "U"]));
    }
}
