using System.Collections.Concurrent;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Core.Integration;

namespace DeckFlow.Studio.Services;

/// <summary>Provides the fresh Web seed defaults without a database or background service.</summary>
public sealed class StudioFeatureFlagCache(ILogger<StudioFeatureFlagCache> logger) : IFeatureFlagCache
{
    private readonly ConcurrentDictionary<string, byte> _warnedKeys = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public bool IsEnabled(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (FeatureFlagSeedDefaults.SeedDefaults.TryGetValue(key, out bool enabled))
        {
            return enabled;
        }

        if (_warnedKeys.TryAdd(key, 0))
        {
            logger.LogWarning("Unknown feature flag {Key}; defaulting to enabled", key);
        }

        return true;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, bool> Snapshot() => FeatureFlagSeedDefaults.SeedDefaults;

    /// <inheritdoc />
    public Task ReloadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
