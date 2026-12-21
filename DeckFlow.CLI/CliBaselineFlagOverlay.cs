using System.Collections.ObjectModel;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Manabase;

namespace DeckFlow.CLI;

/// <summary>Enables community baseline display only within the CLI process.</summary>
internal sealed class CliBaselineFlagOverlay : IFeatureFlagCache
{
    private readonly IFeatureFlagCache _inner;

    /// <summary>Wraps the existing cache without changing the persistent flag store.</summary>
    public CliBaselineFlagOverlay(IFeatureFlagCache inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    // Why: PD-02 enables a display-only flag in process; this override is never persisted.
    /// <inheritdoc />
    public bool IsEnabled(string key) => string.Equals(key, ManabaseAnalysisFlagKeys.BaselineFlagKey, StringComparison.Ordinal) || _inner.IsEnabled(key);

    /// <inheritdoc />
    public IReadOnlyDictionary<string, bool> Snapshot()
    {
        var flags = new Dictionary<string, bool>(_inner.Snapshot(), StringComparer.Ordinal)
        {
            [ManabaseAnalysisFlagKeys.BaselineFlagKey] = true,
        };
        return new ReadOnlyDictionary<string, bool>(flags);
    }

    /// <inheritdoc />
    public Task ReloadAsync(CancellationToken cancellationToken = default) => _inner.ReloadAsync(cancellationToken);
}
