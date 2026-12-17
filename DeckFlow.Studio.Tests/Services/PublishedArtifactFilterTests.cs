using DeckFlow.Studio.Services;

namespace DeckFlow.Studio.Tests.Services;

public sealed class PublishedArtifactFilterTests
{
    private static readonly PublishedArtifactSummary[] Items =
    [
        new("a", "one", "One", "A", null, null, null, ["Midrange"], ["Battlecruiser"], ["Draw"], "Alpha beta", false),
        new("b", "two", "Two", "B", null, null, null, ["Midrange"], ["Other"], [], "Alpha gamma", false),
        new("c", "two", "Two", "C", null, null, null, [], ["Battlecruiser"], [], "Beta gamma", false),
    ];

    [Fact]
    public void Apply_RequiresAllTagsAcrossDimensionsIgnoringCase()
        => Assert.Equal(Items[0], Assert.Single(PublishedArtifactFilter.Apply(Items, [("ARCHETYPE", "midrange"), ("bracket", "BATTLECRUISER")], null)));

    [Fact]
    public void Apply_RequiresAllWhitespaceSeparatedQueryTermsIgnoringCase()
        => Assert.Equal(Items[0], Assert.Single(PublishedArtifactFilter.Apply(Items, [], " ALPHA\tBeta ")));

    [Fact]
    public void Apply_EmptySelectionsReturnAll()
        => Assert.Equal(Items, PublishedArtifactFilter.Apply(Items, [], "  "));

    [Fact]
    public void GetCounts_UsesCurrentAndResultIncludingSearchAndZeroCounts()
    {
        var items = new[]
        {
            Items[0] with { Archetype = ["Aggro", "Control", "control"], Bracket = ["Battlecruiser"] },
            Items[1] with { Archetype = ["Aggro"], Bracket = ["Clash"] },
            Items[2] with { Archetype = ["Control"], Bracket = ["Battlecruiser"] },
        };
        var filtered = PublishedArtifactFilter.Apply(items,
            [("archetype", "aggro"), ("archetype", "control"), ("bracket", "battlecruiser")], "beta");

        Assert.Equal(items[0], Assert.Single(filtered));
        Assert.Equal(new[] { ("Aggro", 1), ("Control", 1) },
            PublishedArtifactFacets.GetCounts(items, filtered, "archetype"));
        Assert.Equal(new[] { ("Battlecruiser", 1), ("Clash", 0) },
            PublishedArtifactFacets.GetCounts(items, filtered, "bracket"));
        Assert.All(PublishedArtifactFacets.GetCounts(items,
            PublishedArtifactFilter.Apply(items, [], "no-match"), "bracket"), tag => Assert.Equal(0, tag.Count));
    }

    [Fact]
    public void GetCounts_CountsArtifactsAndHandlesEmptyCatalog()
    {
        Assert.Equal(new[] { ("Battlecruiser", 2), ("Other", 1) },
            PublishedArtifactFacets.GetCounts(Items, Items, "bracket"));
        Assert.Empty(PublishedArtifactFacets.GetCounts([], [], "bracket"));
    }

    [Fact]
    public void GetCounts_OrdersBracketsThenUnknownValuesAlphabetically()
    {
        var items = new[]
        {
            Items[0] with { Bracket = ["Zulu", "cEDH", "Optimized", "Clash", "Unlimited", "Exhibition", "alpha", "High-Power", "Battlecruiser"] },
        };

        Assert.Equal(new[] { "Exhibition", "Battlecruiser", "Clash", "High-Power", "Unlimited", "cEDH", "alpha", "Optimized", "Zulu" },
            PublishedArtifactFacets.GetCounts(items, items, "BRACKET").Select(tag => tag.Value));
    }

    [Theory]
    [InlineData("archetype")]
    [InlineData("card_category")]
    public void GetCounts_OrdersOtherDimensionsAlphabetically(string dimension)
    {
        var items = new[] { Items[0] with { Archetype = ["Zulu", "alpha"], CardCategory = ["Zulu", "alpha"] } };

        Assert.Equal(new[] { "alpha", "Zulu" },
            PublishedArtifactFacets.GetCounts(items, items, dimension).Select(tag => tag.Value));
    }
}
