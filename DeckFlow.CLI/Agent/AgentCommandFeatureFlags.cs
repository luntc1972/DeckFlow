using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Core.Integration;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCommandFeatureFlags(IReadOnlyDictionary<string, bool> flags) : IFeatureFlagCache
{
    /// <inheritdoc />
    public bool IsEnabled(string key) => flags.GetValueOrDefault(key, defaultValue: true);

    /// <inheritdoc />
    public IReadOnlyDictionary<string, bool> Snapshot() => flags;

    /// <inheritdoc />
    public Task ReloadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
