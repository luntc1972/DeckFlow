using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests.Services.Agent;

public sealed class AgentRunServiceOutcomeTests : BunitContext, IDisposable
{
    private const string Uncertainty = "Bracket evidence could not be verified.";
    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-studio-outcome-").FullName;

    [Fact]
    public async Task GetOutcomeAsync_FinalizedRun_ReturnsStoredStoppingReasonAndUncertainty()
    {
        var (runId, _) = WriteFinalizedRun();
        var service = Services.GetRequiredService<IAgentRunService>();

        var result = await service.GetOutcomeAsync(runId);

        Assert.NotNull(result.Value);
        Assert.True(result.Value.IsFinalized);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, result.Value.StoppingReason);
        Assert.Equal(Uncertainty, Assert.Single(result.Value.Uncertainties));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetOutcomeAsync_MissingOrCorruptFinishBlob_ReturnsFailure(bool corrupt)
    {
        var (runId, path) = WriteFinalizedRun();
        if (corrupt)
        {
            File.WriteAllText(path, "{}");
        }
        else
        {
            File.Delete(path);
        }

        var result = await Services.GetRequiredService<IAgentRunService>().GetOutcomeAsync(runId);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Null(result.Value);
        Assert.Equal("Finish evidence could not be read.", result.Message);
    }

    private (Guid RunId, string FinishBlobPath) WriteFinalizedRun()
    {
        Services.AddSingleton(AgentRunServiceTests.RunClock);
        Services.AddStoreBackedAgentWorkbench(_root);
        var (runId, revisionId) = AgentRunServiceTests.WriteRun(_root, Services, AgentMode.Tune);
        var id = runId.ToString("D");
        var store = new AgentRunStore(_root, Services.GetRequiredService<IAgentRunRootProbe>(),
            AgentRunServiceTests.RunClock, retryCount: 0);
        var finished = store.FinishRevision(id, revisionId, evaluation: new()
        {
            Decision = AgentEvaluationDecision.Accepted,
            Reason = "Stored finish evaluation.",
            StoppingReason = AgentEvaluationStoppingReason.Satisfied,
            Gates = [new() { Status = AgentEvaluationGateStatus.Unknown, Reason = Uncertainty }]
        });
        Assert.Null(finished.Error);

        var state = store.Open(id).Value;
        Assert.NotNull(state);
        var finish = Assert.Single(state.Decisions, decision => decision.Operation == AgentOperation.Finish);
        var runDirectory = Path.GetDirectoryName(AgentRunServiceTests.StatePath(_root, runId))!;
        return (runId, AgentRunStore.BlobPath(runDirectory, Assert.Single(finish.EvidenceHashes)));
    }

    void IDisposable.Dispose()
    {
        try
        {
            base.Dispose();
        }
        finally
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
