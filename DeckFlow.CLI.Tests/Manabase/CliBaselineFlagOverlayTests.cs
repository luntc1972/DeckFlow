using DeckFlow.CLI;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Manabase;
using Xunit;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Tests.Manabase;

public sealed class CliBaselineFlagOverlayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Snapshot_BaselineMissingOrFalse_OverridesOnlyBaseline(bool present)
    {
        var inner = new FakeCache();
        if (present) inner.Flags[ManabaseAnalysisFlagKeys.BaselineFlagKey] = false;
        inner.Flags["accuracy"] = false;
        inner.Flags["scry-credit"] = true;
        var overlay = new CliBaselineFlagOverlay(inner);
        var snapshot = overlay.Snapshot();
        Assert.True(snapshot[ManabaseAnalysisFlagKeys.BaselineFlagKey]);
        Assert.False(snapshot["accuracy"]);
        Assert.True(snapshot["scry-credit"]);
        Assert.False(snapshot.ContainsKey("absent"));
        Assert.True(overlay.IsEnabled(ManabaseAnalysisFlagKeys.BaselineFlagKey));
        Assert.False(overlay.IsEnabled("accuracy"));
        Assert.True(overlay.IsEnabled("scry-credit"));
        Assert.False(inner.IsEnabled(ManabaseAnalysisFlagKeys.BaselineFlagKey));
        inner.Flags["scry-credit"] = false;
        Assert.True(snapshot["scry-credit"]);
    }

    [Fact]
    public async Task ReloadAsync_Called_DelegatesToInner()
    {
        var inner = new FakeCache();
        await new CliBaselineFlagOverlay(inner).ReloadAsync();
        Assert.Equal(1, inner.Reloads);
    }

    internal sealed class FakeCache : IFeatureFlagCache
    {
        public Dictionary<string, bool> Flags { get; } = new(StringComparer.Ordinal);
        public int Reloads { get; private set; }
        public bool IsEnabled(string key) => Flags.TryGetValue(key, out bool value) && value;
        public IReadOnlyDictionary<string, bool> Snapshot() => Flags;
        public Task ReloadAsync(CancellationToken cancellationToken = default)
        {
            Reloads++;
            return Task.CompletedTask;
        }
    }
}
