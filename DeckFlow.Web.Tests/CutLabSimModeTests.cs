using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.FeatureFlags;
using Xunit;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Tests;

/// <summary>Verifies that a Cut Lab mode instance uses a single flag value.</summary>
public sealed class CutLabSimModeTests
{
    /// <summary>Flag changes affect the next instance after the first read.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinalRolesOn_FlagFlippedAfterFirstRead_ValueUnchanged(bool initialValue)
    {
        var flags = new MutableFlags { Enabled = !initialValue };
        var mode = new CutLabSimMode(flags);
        flags.Enabled = initialValue;

        Assert.Equal(initialValue, mode.FinalRolesOn);
        flags.Enabled = !initialValue;

        Assert.Equal(initialValue, mode.FinalRolesOn);
        Assert.Equal(!initialValue, new CutLabSimMode(flags).FinalRolesOn);
    }

    private sealed class MutableFlags : IFeatureFlagCache
    {
        public bool Enabled { get; set; }

        public bool IsEnabled(string key) => true;

        public IReadOnlyDictionary<string, bool> Snapshot() =>
            new Dictionary<string, bool> { [CutLabSimPlanRoleMapper.SimFinalRolesFlagKey] = Enabled };

        public Task ReloadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
