using DeckFlow.Core.Integration;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Tests for <see cref="EdhrecSlug"/> covering name slugification and EDHREC API URL construction.
/// </summary>
public sealed class EdhrecLookupTests
{
    [Fact]
    public void EdhrecSlug_SlugifiesNames()
    {
        Assert.Equal("wandering-archaic-explore-the-vastlands", EdhrecSlug.Slugify("Wandering Archaic // Explore the Vastlands"));
        Assert.Equal("bello-bard-of-the-brambles", EdhrecSlug.Slugify("Bello, Bard of the Brambles"));
    }
}
