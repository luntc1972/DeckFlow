using DeckFlow.Core.Filtering;
using Xunit;

namespace DeckFlow.Core.Tests.Filtering;

public sealed class CommanderColorIdentityTests
{
    [Fact]
    public void Union_PartnerPair_ReturnsWubrgOrderedUnion()
    {
        Assert.Equal(new[] { "W", "U", "G" }, CommanderColorIdentity.Union([["G"], ["W", "U"]]));
        Assert.Equal(new[] { "W", "U", "G" }, CommanderColorIdentity.Union([["g", "W"], ["u", "G"]]));
    }

    [Fact]
    public void Union_Empty_ReturnsEmpty()
    {
        Assert.Empty(CommanderColorIdentity.Union([]));
    }

    [Fact]
    public void Union_Colorless_ReturnsEmpty()
    {
        Assert.Empty(CommanderColorIdentity.Union([[], []]));
    }
}
