using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.CreatorStyleRubric;
using DeckFlow.Studio.Models;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests;

public sealed class CreatorStyleCoordinatorTests
{
    [Fact]
    public async Task GetAvailableCreatorsAsync_SuppressedCreator_IsNotListed()
    {
        var store = new CreatorStyleTestStore("suppressed", "control");
        var suppression = new FakeCreatorSuppressionStore();
        suppression.Suppressed.Add("suppressed");
        var coordinator = Create(store, new CreatorStyleTestPackets(), new FakeCreatorSuppressionGate(suppression));
        Assert.Equal("control", Assert.Single(await coordinator.GetAvailableCreatorsAsync()).Slug);
    }

    [Fact]
    public async Task GetAvailableCreatorsAsync_LinkedSuppressedCreator_IsNotListed()
    {
        var suppression = new FakeCreatorSuppressionStore();
        suppression.Rows.Add(new CreatorSuppression { Slug = "linked-display", Aliases = [], Reason = "test", RequestedUtc = DateTimeOffset.UnixEpoch });
        var resolver = new FakeCreatorIdentityResolver();
        resolver.Identities["requested-slug"] = new CreatorIdentity("canonical", [], ["linked-display"], []);
        var coordinator = Create(new CreatorStyleTestStore("requested-slug", "control"), new CreatorStyleTestPackets(), new CreatorSuppressionGate(resolver, suppression));
        Assert.Equal("control", Assert.Single(await coordinator.GetAvailableCreatorsAsync()).Slug);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetAvailableCreatorsAsync_SuppressionReadFailure_Propagates(bool notSupported)
    {
        var packets = new CreatorStyleTestPackets();
        var suppression = new FakeCreatorSuppressionStore();
        var coordinator = Create(new CreatorStyleTestStore("control"), packets, new FakeCreatorSuppressionGate(suppression));
        Assert.Single(await coordinator.GetAvailableCreatorsAsync());
        suppression.ReadException = notSupported ? new NotSupportedException() : new InvalidOperationException("suppression unavailable");
        await Assert.ThrowsAsync(suppression.ReadException.GetType(), () => coordinator.GetAvailableCreatorsAsync());
        Assert.Empty(packets.Requests);
    }

    [Theory]
    [InlineData("", "deck", "Select a creator.")]
    [InlineData("control", "", "Provide a deck URL or pasted decklist.")]
    [InlineData("suppressed", "deck", "This creator is suppressed and cannot be used for critique.")]
    public async Task BuildAsync_InvalidOrSuppressedRequest_SkipsPacket(string slug, string deck, string notice)
    {
        var packets = new CreatorStyleTestPackets();
        var suppression = new FakeCreatorSuppressionStore();
        suppression.Suppressed.Add("suppressed");
        var coordinator = Create(new CreatorStyleTestStore("control", "suppressed"), packets, new FakeCreatorSuppressionGate(suppression));
        var (result, _) = await coordinator.BuildAsync(new CreatorStyleRequest { CreatorSlug = slug, DeckText = deck });
        Assert.Equal(notice, result.Notice);
        Assert.Empty(packets.Requests);
        Assert.Equal("control", Assert.Single(await coordinator.GetAvailableCreatorsAsync()).Slug);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Profile has insufficient samples.")]
    public async Task BuildAsync_ValidRequest_ReturnsPacketAndNotice(string? notice)
    {
        var packets = new CreatorStyleTestPackets { Result = CreatorStyleTestPackets.Packet(notice) };
        var coordinator = Create(new CreatorStyleTestStore("control"), packets);
        var request = new CreatorStyleRequest { CreatorSlug = "control", DeckText = "1 Sol Ring" };
        var (result, _) = await coordinator.BuildAsync(request);
        Assert.Same(request, Assert.Single(packets.Requests));
        Assert.Equal(notice, result.Notice);
        Assert.Equal("packet text", result.ArtifactText);
    }

    [Fact]
    public async Task BuildAsync_EmptyCorpus_ReturnsCanonicalNotice()
    {
        var coordinator = Create(new CreatorStyleTestStore(), new CreatorStyleTestPackets());
        Assert.Empty(await coordinator.GetAvailableCreatorsAsync());
        var (result, _) = await coordinator.BuildAsync(new CreatorStyleRequest { CreatorSlug = "control", DeckText = "deck" });
        Assert.Equal("No creator style profiles are seeded yet. Run the operator pipeline to populate one, then come back and pick a creator here.", result.Notice);
        Assert.Equal("packet text", result.ArtifactText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BuildAsync_ProfileListingThrows_ReturnsGenericFailureNotice(bool notSupported)
    {
        var store = new CreatorStyleTestStore("control")
        {
            Load = _ => throw (notSupported ? new NotSupportedException() : new InvalidOperationException())
        };
        var packets = new CreatorStyleTestPackets();
        var coordinator = Create(store, packets);
        var (result, summaries) = await coordinator.BuildAsync(new CreatorStyleRequest { CreatorSlug = "control", DeckText = "deck" });
        Assert.Equal("Something went wrong building the critique packet. Try again in a few minutes.", result.Notice);
        Assert.Empty(result.ArtifactText);
        Assert.Null(summaries);
        Assert.Empty(packets.Requests);
    }

    [Theory]
    [InlineData(false, "Something went wrong building the critique packet. Try again in a few minutes.")]
    [InlineData(true, "The request was canceled before a critique could be generated. Try again.")]
    public async Task BuildAsync_PacketServiceThrows_ReturnsOperatorNotice(bool canceled, string notice)
    {
        var packets = new CreatorStyleTestPackets { Exception = canceled ? new OperationCanceledException() : new InvalidOperationException() };
        var coordinator = Create(new CreatorStyleTestStore("control"), packets);
        var (result, _) = await coordinator.BuildAsync(new CreatorStyleRequest { CreatorSlug = "control", DeckText = "deck" });
        Assert.Equal(notice, result.Notice);
        Assert.Empty(result.ArtifactText);
    }

    [Fact]
    public async Task BuildAsync_ReloadFailure_LogsOneError()
    {
        var logger = new DeckFlow.Studio.Tests.ViewModels.CreatorProfileCoordinatorTests.LevelLogger<CreatorStyleCoordinator>();
        var suppression = new FakeCreatorSuppressionStore { ReadException = new InvalidOperationException("read failed") };
        var coordinator = new CreatorStyleCoordinator(new CreatorStyleTestStore("control"), new CreatorStyleTestPackets(), new FakeCreatorSuppressionGate(suppression), logger);
        var (result, _) = await coordinator.BuildAsync(new CreatorStyleRequest { CreatorSlug = "control", DeckText = "deck" });
        Assert.Equal("Something went wrong building the critique packet. Try again in a few minutes.", result.Notice);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Error, Assert.Single(logger.Levels));
        Assert.Equal("Creator-style packet build failed for creator {CreatorSlug}.", Assert.Single(logger.Templates));
    }

    internal static CreatorStyleCoordinator Create(CreatorStyleTestStore store, CreatorStyleTestPackets packets, ICreatorSuppressionGate? gate = null)
        => new(store, packets, gate ?? new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore()), NullLogger<CreatorStyleCoordinator>.Instance);
}

internal sealed class CreatorStyleTestStore(params string[] slugs) : ICreatorStyleProfileStore
{
    public Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task UpsertAsync(CreatorStyleProfile profile, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<CreatorStyleProfile?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) => Task.FromResult<CreatorStyleProfile?>(null);
    public Func<CancellationToken, Task<IReadOnlyList<CreatorStyleProfileSummary>>>? Load { get; init; }

    public Task<IReadOnlyList<CreatorStyleProfileSummary>> GetAllAsync(CancellationToken cancellationToken = default)
        => Load?.Invoke(cancellationToken) ?? Task.FromResult<IReadOnlyList<CreatorStyleProfileSummary>>(slugs.Select(slug => new CreatorStyleProfileSummary { Slug = slug, Platform = "youtube", MinDecks = 5, UpdatedUtc = DateTimeOffset.UnixEpoch }).ToArray());
}

internal sealed class CreatorStyleTestPackets : ICreatorStylePacketService
{
    public List<CreatorStyleRequest> Requests { get; } = [];
    public Exception? Exception { get; init; }
    public CreatorStylePacketResult Result { get; init; } = Packet(null);

    public Task<CreatorStylePacketResult> BuildAsync(CreatorStyleRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        return Exception is null ? Task.FromResult(Result) : Task.FromException<CreatorStylePacketResult>(Exception);
    }

    public static CreatorStylePacketResult Packet(string? notice) => new()
    {
        ArtifactText = "packet text",
        RubricScores = new RubricScoreResult { CreatorSlug = "control", MetricScores = [] },
        Exemplars = [],
        ValidatedWhitelist = [],
        ValidatedComboCards = [],
        GroundingDegraded = false,
        Notice = notice,
    };
}
