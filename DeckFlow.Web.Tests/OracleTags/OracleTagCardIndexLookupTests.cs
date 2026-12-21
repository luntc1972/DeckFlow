using DeckFlow.Core.Integration;
using DeckFlow.Core.OracleTags;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Extensions;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using Xunit;

namespace DeckFlow.Web.Tests.OracleTags;

public sealed class OracleTagCardIndexLookupTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

    [Theory]
    [InlineData("Fire // Ice")]
    [InlineData("fire // ice")]
    [InlineData("Fire")]
    public async Task Lookup_ReturnsNormalizedTags(string cardName)
    {
        var lookup = CreateLookupWithIndex(enabled: true);

        var tags = await lookup.LookupOracleTagsAsync(cardName);

        Assert.Equal(new[] { "Card Draw", "Spot Removal" }, tags);
    }

    [Theory]
    [InlineData("Unknown card", true)]
    [InlineData("Fire // Ice", false)]
    public async Task Lookup_ReturnsEmptyForUnknownCardOrDisabledFlag(string cardName, bool enabled)
    {
        var lookup = CreateLookupWithIndex(enabled);

        Assert.Empty(await lookup.LookupOracleTagsAsync(cardName));
    }

    [Theory]
    [InlineData(OracleTagCardIndexLoadStatus.Missing)]
    [InlineData(OracleTagCardIndexLoadStatus.Invalid)]
    public async Task UnavailableIndex_ReturnsEmptyAndExposesLoadStatus(OracleTagCardIndexLoadStatus expected)
    {
        var path = Path.Combine(_directory.FullName, "latest.json");
        if (expected == OracleTagCardIndexLoadStatus.Invalid)
            File.WriteAllText(path, "{");

        var provider = new OracleTagCardIndexProvider(path);
        var lookup = new OracleTagCardIndexLookupService(provider, new FakeFeatureFlagCache());

        Assert.Empty(await lookup.LookupOracleTagsAsync("Fire // Ice"));
        Assert.Null(provider.Index);
        Assert.Equal(expected, provider.LoadStatus);
    }

    [Fact]
    public void WebRegistration_ResolvesIndexLookupWithoutTaggerHttpClient()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IFeatureFlagCache>(new FakeFeatureFlagCache());
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowScryfallServices();
        services.AddDeckFlowBundledDataProviders(AppContext.BaseDirectory);
        using var provider = services.BuildServiceProvider();

        Assert.IsType<OracleTagCardIndexLookupService>(provider.GetRequiredService<IScryfallTaggerLookupService>());
        var options = provider.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>();
        Assert.NotEmpty(options.Get("scryfall-rest").HttpClientActions);
        Assert.DoesNotContain(services, descriptor =>
            descriptor.ServiceType == typeof(IConfigureOptions<HttpClientFactoryOptions>) &&
            descriptor.ImplementationInstance is ConfigureNamedOptions<HttpClientFactoryOptions> { Name: "scryfall-tagger" });
    }

    public void Dispose() => _directory.Delete(recursive: true);

    private OracleTagCardIndexLookupService CreateLookupWithIndex(bool enabled)
    {
        var cardId = Guid.NewGuid();
        var cardNames = new Dictionary<Guid, string> { [cardId] = "Fire // Ice" };
        OracleTagging[] taggings = [new(cardId, "1")];
        OracleTag[] tags =
        [
            new(Guid.NewGuid(), "spot-removal", [], [], taggings),
            new(Guid.NewGuid(), "card_draw", [], [], taggings),
            new(Guid.NewGuid(), "spot removal", [], [], taggings),
        ];
        var index = OracleTagCardIndexBuilder.Build(tags, cardNames, DateTimeOffset.UnixEpoch,
            "2026-01-01T00:00:00Z", out _);
        var path = Path.Combine(_directory.FullName, "latest.json");
        File.WriteAllText(path, OracleTagCardIndexJson.Serialize(index));

        var flags = new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            ["service.scryfall-tagger.enabled"] = enabled,
        });
        return new OracleTagCardIndexLookupService(new OracleTagCardIndexProvider(path), flags);
    }
}
