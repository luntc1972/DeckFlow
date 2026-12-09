using System.Threading.Tasks;
using DeckFlow.Studio.ViewModels;
using Xunit;

namespace DeckFlow.Studio.Tests;

/// <summary>
/// Tests for <see cref="CreatorManagementCoordinator.LinkCreatorToSourceAsync"/> (P87): links the
/// right creator by its normalized channel ref, or no-ops when the ref is unknown.
/// </summary>
public sealed class CreatorManagementCoordinatorTests
{
    private static CreatorManagementCoordinator Create(FakeCreatorSourceStore store)
        => new(store, new FakeContentKbOrchestrator(), new FakeCreatorSuppressionStore(), TimeProvider.System, new FakeCreatorIdentityResolver(),
            new DeckFlow.Studio.Services.CreatorStyle.CreatorSuppressionGate(new FakeCreatorIdentityResolver(), new FakeCreatorSuppressionStore()));

    [Fact]
    public async Task ResolveCanonicalSlugsAsync_ThreeCreators_BatchesAndMatchesIndividualSlugs()
    {
        var store = new FakeCreatorSourceStore();
        store.Seed(("Creator A", "https://youtube.com/@A"), ("Creator B", "https://youtube.com/@B"), ("Creator C", "https://youtube.com/@C"));
        var resolver = new FakeCreatorIdentityResolver();
        resolver.Identities["Creator A"] = new("canonical-a", [], [], []);
        resolver.Identities["https://youtube.com/@A"] = new("other-a", [], [], []);
        resolver.Identities["https://youtube.com/@B"] = new("canonical-b", [], [], []);
        var suppressions = new FakeCreatorSuppressionStore();
        var coordinator = new CreatorManagementCoordinator(store, new FakeContentKbOrchestrator(), suppressions, TimeProvider.System, resolver,
            new DeckFlow.Studio.Services.CreatorStyle.CreatorSuppressionGate(resolver, suppressions));
        var creators = await store.ListAsync();

        var slugs = await coordinator.ResolveCanonicalSlugsAsync(creators);

        Assert.Equal(2, resolver.ResolveManyAsyncCalls);
        Assert.Equal(0, resolver.ResolveAsyncCalls);
        Assert.Equal(3, slugs.Count);
        foreach (var creator in creators)
        {
            Assert.Equal(await coordinator.ResolveCanonicalSlugAsync(creator), slugs[creator.Id]);
        }
    }

    [Fact]
    public async Task ResolveCanonicalSlugsAsync_AllNamesResolve_SkipsConflictingChannelRef()
    {
        var store = new FakeCreatorSourceStore();
        store.Seed(("Creator A", "https://youtube.com/@A"), ("Creator B", "https://youtube.com/@B"));
        var resolver = new FakeCreatorIdentityResolver { ThrowOn = "https://youtube.com/@A" };
        resolver.Identities["Creator A"] = new("canonical-a", [], [], []);
        resolver.Identities["Creator B"] = new("canonical-b", [], [], []);
        var suppressions = new FakeCreatorSuppressionStore();
        var coordinator = new CreatorManagementCoordinator(store, new FakeContentKbOrchestrator(), suppressions, TimeProvider.System, resolver,
            new DeckFlow.Studio.Services.CreatorStyle.CreatorSuppressionGate(resolver, suppressions));
        var creators = await store.ListAsync();

        var slugs = await coordinator.ResolveCanonicalSlugsAsync(creators);

        Assert.Equal(1, resolver.ResolveManyAsyncCalls);
        Assert.Equal(0, resolver.ResolveAsyncCalls);
        Assert.Equal("canonical-a", slugs[creators.Single(creator => creator.DisplayName == "Creator A").Id]);
        Assert.Equal("canonical-b", slugs[creators.Single(creator => creator.DisplayName == "Creator B").Id]);
    }

    [Fact]
    public async Task LinkCreatorToSourceAsync_MatchingRef_LinksCreatorWithCanonicalSlug()
    {
        var store = new FakeCreatorSourceStore();
        store.Seed(("Creator A", "https://youtube.com/@A"));
        var creator = (await store.ListAsync()).Single();

        var linked = await Create(store).LinkCreatorToSourceAsync(
            "https://youtube.com/@A", contentSourceId: 55, canonicalSlug: "creator-a");

        Assert.True(linked);
        var call = Assert.Single(store.LinkCalls);
        Assert.Equal((creator.Id, 55L, "creator-a"), call);
    }

    [Fact]
    public async Task LinkCreatorToSourceAsync_RefDiffersOnlyByCaseAndWhitespace_StillLinks()
    {
        // A creator saved by handle links even when the harvest passes a differently-cased/spaced
        // form of the same ref — the link keys on the normalized ref, not an exact string.
        var store = new FakeCreatorSourceStore();
        store.Seed(("Creator A", "https://youtube.com/@A"));

        var linked = await Create(store).LinkCreatorToSourceAsync(
            "  https://YouTube.com/@A  ", contentSourceId: 7, canonicalSlug: "creator-a");

        Assert.True(linked);
        Assert.Single(store.LinkCalls);
    }

    [Fact]
    public async Task LinkCreatorToSourceAsync_UnknownRef_NoOpReturnsFalse()
    {
        var store = new FakeCreatorSourceStore();
        store.Seed(("Creator A", "https://youtube.com/@A"));

        var linked = await Create(store).LinkCreatorToSourceAsync(
            "https://youtube.com/@Unknown", contentSourceId: 9, canonicalSlug: "unknown");

        Assert.False(linked);
        Assert.Empty(store.LinkCalls);
    }
}
