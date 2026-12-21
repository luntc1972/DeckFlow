using DeckFlow.Studio.Extensions;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;
using DeckFlow.Core.Integration;

namespace DeckFlow.Studio.Tests.Services;

public sealed class StudioFeatureFlagCacheTests
{
    [Fact]
    public async Task AddStudioFeatureFlags_FreshDatabase_MatchesSeedWithoutStoreOrHostedService()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new FeatureFlagStore(Path.Combine(directory, "seed.db"));
            IReadOnlyDictionary<string, bool> expected = await store.GetAllAsync();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddStudioFeatureFlags();
            using ServiceProvider provider = services.BuildServiceProvider();
            var cache = provider.GetRequiredService<IFeatureFlagCache>();

            Assert.Null(provider.GetService<IFeatureFlagStore>());
            Assert.Empty(provider.GetServices<IHostedService>());
            Assert.Equal(expected.OrderBy(pair => pair.Key), cache.Snapshot().OrderBy(pair => pair.Key));
            foreach (var pair in expected)
            {
                Assert.Equal(pair.Value, cache.IsEnabled(pair.Key));
            }
            Assert.True(cache.IsEnabled("unknown.flag"));
            await cache.ReloadAsync();
            Assert.Equal(expected.OrderBy(pair => pair.Key), cache.Snapshot().OrderBy(pair => pair.Key));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, true);
        }
    }
}
