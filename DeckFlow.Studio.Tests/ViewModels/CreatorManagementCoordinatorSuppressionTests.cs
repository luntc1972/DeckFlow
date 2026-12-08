using DeckFlow.Core.Content;
using DeckFlow.Studio.ViewModels;
using Xunit;

namespace DeckFlow.Studio.Tests;

public sealed class CreatorManagementCoordinatorSuppressionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SuppressCreatorAsync_AddsLocalSuppression()
    {
        var store = new FakeCreatorSuppressionStore();
        var coordinator = new CreatorManagementCoordinator(new FakeCreatorSourceStore(), new FakeContentKbOrchestrator(), store, new FakeSuppressionTimeProvider(Now), new FakeCreatorIdentityResolver(), new DeckFlow.Studio.Services.CreatorStyle.CreatorSuppressionGate(new FakeCreatorIdentityResolver(), store));
        await coordinator.SuppressCreatorAsync("creator-a", ["Creator A"], "test", "note");
        var row = Assert.Single(await store.ListAsync());
        Assert.Equal("creator-a", row.Slug);
        Assert.Equal(["Creator A"], row.Aliases);
        Assert.Equal("test", row.Reason);
        Assert.Equal("note", row.Note);
        Assert.Equal(Now, row.RequestedUtc);
    }

    [Fact]
    public async Task SuppressCreatorAsync_FromSource_StoresCanonicalSlugAndIdentityAliases()
    {
        var creators = new FakeCreatorSourceStore();
        creators.Seed(("Creator A", "https://youtube.com/@CreatorA"));
        var creator = Assert.Single(await creators.ListAsync());
        var store = new FakeCreatorSuppressionStore();
        var resolver = new FakeCreatorIdentityResolver();
        resolver.Identities[creator.DisplayName] = new CreatorIdentity(
            "canonical-creator", [creator.Id],
            ["Identity Display Name", "IDENTITY DISPLAY NAME"],
            ["legacy-folder"]);
        var coordinator = new CreatorManagementCoordinator(
            creators, new FakeContentKbOrchestrator(), store, new FakeSuppressionTimeProvider(Now),
            resolver, new DeckFlow.Studio.Services.CreatorStyle.CreatorSuppressionGate(resolver, store));

        await coordinator.SuppressCreatorAsync(creator);

        var row = Assert.Single(await store.ListAsync());
        Assert.NotEqual(creator.SourceSlug, row.Slug);
        Assert.Equal("canonical-creator", row.Slug);
        string[] expectedAliases =
            ["Creator A", "https://youtube.com/@CreatorA", "Identity Display Name", "legacy-folder"];
        Assert.Equal(expectedAliases.Length, row.Aliases.Count);
        Assert.True(expectedAliases.ToHashSet(CreatorSuppressionMatcher.ValueComparer).SetEquals(row.Aliases),
            $"Unexpected aliases: {string.Join(", ", row.Aliases)}");
    }

    [Fact]
    public async Task SuppressCreatorAsync_WithoutIdentity_StoresCreatorAliases()
    {
        var creators = new FakeCreatorSourceStore();
        creators.Seed(("Creator A", "https://youtube.com/@CreatorA"));
        var creator = Assert.Single(await creators.ListAsync());
        var store = new FakeCreatorSuppressionStore();
        var resolver = new FakeCreatorIdentityResolver();
        var coordinator = new CreatorManagementCoordinator(
            creators, new FakeContentKbOrchestrator(), store, new FakeSuppressionTimeProvider(Now),
            resolver, new DeckFlow.Studio.Services.CreatorStyle.CreatorSuppressionGate(resolver, store));

        await coordinator.SuppressCreatorAsync(creator);

        var row = Assert.Single(await store.ListAsync());
        Assert.Equal(creator.SourceSlug, row.Slug);
        Assert.Equal([creator.DisplayName, creator.ChannelRef], row.Aliases);
    }

    [Fact]
    public async Task UnsuppressCreatorAsync_RemovesIt()
    {
        var store = new FakeCreatorSuppressionStore();
        var coordinator = new CreatorManagementCoordinator(new FakeCreatorSourceStore(), new FakeContentKbOrchestrator(), store, new FakeSuppressionTimeProvider(Now), new FakeCreatorIdentityResolver(), new DeckFlow.Studio.Services.CreatorStyle.CreatorSuppressionGate(new FakeCreatorIdentityResolver(), store));
        await coordinator.SuppressCreatorAsync("creator-a", ["Creator A"], "test", null);
        var creators = new FakeCreatorSourceStore();
        creators.Seed(("Creator A", "https://youtube.com/@A"));
        var creator = Assert.Single(await creators.ListAsync());
        await store.SuppressAsync("creator-b", ["Creator A"], "test", Now, null);
        Assert.False(await coordinator.UnsuppressCreatorAsync(creator, "creator-b"));
        Assert.True(await coordinator.UnsuppressCreatorAsync(creator, "creator-a"));
        Assert.Equal("creator-b", Assert.Single(await store.ListAsync()).Slug);
    }

    [Fact]
    public async Task SuppressFromCreatorSources_ExcludesCreatorFromHarvestPlan()
    {
        var creators = new FakeCreatorSourceStore();
        creators.Seed(("Creator A", "https://youtube.com/@A"));
        var creator = Assert.Single(await creators.ListAsync());
        var store = new FakeCreatorSuppressionStore();
        var coordinator = new CreatorManagementCoordinator(creators, new FakeContentKbOrchestrator(), store, new FakeSuppressionTimeProvider(Now), new FakeCreatorIdentityResolver(), new DeckFlow.Studio.Services.CreatorStyle.CreatorSuppressionGate(new FakeCreatorIdentityResolver(), store));
        await coordinator.SuppressCreatorAsync("creator-a", [creator.DisplayName], "test", null);
        var video = new VideoViewModel("v1", "https://youtu.be/v1", "Test", null, VideoStatus.NotHarvested, "chan1", creator.DisplayName);
        var plan = HarvestPlanner.ResolveChannelGroups([video], "");
        var filter = new CreatorSuppressionFilter(store, new Lazy<ICreatorIdentityResolver>(() => new FakeCreatorIdentityResolver()));
        var suppressedKeys = new HashSet<string>();
        foreach (var group in plan.Groups)
        {
            if (await filter.IsSuppressedAsync(group.ChannelName))
            {
                suppressedKeys.Add(group.ChannelUrl);
            }
        }
        Assert.Single(suppressedKeys);
        var filtered = HarvestPlanner.ExcludeSuppressed(plan, suppressedKeys);
        Assert.Empty(filtered.Groups);
    }

}
