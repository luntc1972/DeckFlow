using DeckFlow.Studio.Services;

namespace DeckFlow.Studio.Tests.Services;

public sealed class PublishedArtifactFilterTests
{
    private static readonly PublishedArtifactSummary[] Items =
    [
        new("a", "one", "One", "A", null, null, null, ["Midrange"], ["Core"], ["Draw"], "Alpha beta", false),
        new("b", "two", "Two", "B", null, null, null, ["Midrange"], ["Other"], [], "Alpha gamma", false),
        new("c", "two", "Two", "C", null, null, null, [], ["Core"], [], "Beta gamma", false),
    ];

    [Fact]
    public void Apply_RequiresAllTagsAcrossDimensionsIgnoringCase()
        => Assert.Equal(Items[0], Assert.Single(PublishedArtifactFilter.Apply(Items, [("ARCHETYPE", "midrange"), ("bracket", "CORE")], null)));

    [Fact]
    public void Apply_RequiresAllWhitespaceSeparatedQueryTermsIgnoringCase()
        => Assert.Equal(Items[0], Assert.Single(PublishedArtifactFilter.Apply(Items, [], " ALPHA\tBeta ")));

    [Fact]
    public void Apply_EmptySelectionsReturnAll()
        => Assert.Equal(Items, PublishedArtifactFilter.Apply(Items, [], "  "));
}
