using DeckFlow.Web.Services.FeatureFlags;

namespace DeckFlow.Core.Tests.AgentTools;

internal sealed class FakeFeatureFlagStore(IReadOnlyDictionary<string, bool>? flags = null) : IFeatureFlagStore
{
    public Task<IReadOnlyDictionary<string, bool>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<string, bool>>(flags ?? new Dictionary<string, bool>());
    public Task SetEnabledAsync(string key, bool enabled, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
