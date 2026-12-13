using DeckFlow.Studio.ViewModels;
using Xunit;

namespace DeckFlow.Studio.Tests.ViewModels;

public sealed class HarvestSessionStateTests
{
    [Fact]
    public async Task RunnerCompletion_IncrementsVersionAndRecordsCompletedKind()
    {
        var runner = new HarvestJobRunner();
        using var state = new HarvestSessionState();
        state.ObserveRunner(runner);
        var initialVersion = state.Version;
        Assert.Null(state.LastCompletedKind);

        await runner.RunAsync(HarvestJobKind.LiveDistill, _ =>
        {
            Assert.Equal(initialVersion, state.Version);
            return Task.FromResult(true);
        });

        Assert.Equal(initialVersion + 1, state.Version);
        Assert.Equal(HarvestJobKind.LiveDistill, state.LastCompletedKind);
        var completedVersion = state.Version;
        Assert.Equal(completedVersion, state.LastCompletedVersion);

        state.InvalidatePendingEligibility();

        Assert.Equal(completedVersion, state.LastCompletedVersion);
    }

    [Fact]
    public void InvalidatePendingEligibility_IncrementsVersion()
    {
        using var state = new HarvestSessionState();
        var initialVersion = state.Version;

        state.InvalidatePendingEligibility();

        Assert.Equal(initialVersion + 1, state.Version);
    }
}
