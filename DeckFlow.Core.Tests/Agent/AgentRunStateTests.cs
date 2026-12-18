using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentRunStateTests
{
    [Fact]
    public void Equals_StatesDifferingOnlyInGoalMeasurement_AreNotEqual()
    {
        var state = CreateState();
        var withMeasurement = state with
        {
            GoalMeasurements = new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>
            {
                [state.CurrentRevisionId] = new Dictionary<int, AgentGoalMeasurement> { [0] = CreateMeasurement(0) },
            },
        };

        Assert.NotEqual(state, withMeasurement);
    }

    [Fact]
    public void Equals_StatesDifferingOnlyInGoalJudgment_AreNotEqual()
    {
        var state = CreateState();
        var withJudgment = state with
        {
            GoalJudgments = new Dictionary<Guid, IReadOnlyDictionary<int, AgentRecordedStrategicJudgment>>
            {
                [state.CurrentRevisionId] = new Dictionary<int, AgentRecordedStrategicJudgment> { [0] = CreateJudgment(0) },
            },
        };

        Assert.NotEqual(state, withJudgment);
    }

    [Fact]
    public void Equals_SameMeasurementsAndJudgmentsInDistinctDictionaries_AreEqualWithSameHash()
    {
        var state = CreateState();
        var first = AddGoalData(state, [state.RunId, state.CurrentRevisionId], [0, 1]);
        var second = AddGoalData(state, [state.CurrentRevisionId, state.RunId], [1, 0]);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    private static AgentRunState AddGoalData(AgentRunState state, Guid[] revisions, int[] goalIndices) => state with
    {
        GoalMeasurements = revisions.ToDictionary(
            revision => revision,
            _ => (IReadOnlyDictionary<int, AgentGoalMeasurement>)goalIndices.ToDictionary(index => index, CreateMeasurement)),
        GoalJudgments = revisions.ToDictionary(
            revision => revision,
            _ => (IReadOnlyDictionary<int, AgentRecordedStrategicJudgment>)goalIndices.ToDictionary(index => index, CreateJudgment)),
    };

    private static AgentGoalMeasurement CreateMeasurement(int index) => new() { OmissionReason = $"Goal {index}" };

    private static AgentRecordedStrategicJudgment CreateJudgment(int index) => new()
    {
        Judgment = new AgentStrategicJudgment
        {
            Assessment = AgentQualitativeAssessment.Favorable,
            Reason = $"Goal {index}",
        },
        RecordedAt = DateTimeOffset.UnixEpoch,
        EvidenceId = Guid.Empty,
    };

    private static AgentRunState CreateState()
    {
        var runId = Guid.NewGuid();
        return new AgentRunState
        {
            RunId = runId,
            RunSpec = new AgentRunSpec { RunId = runId },
            CurrentRevisionId = Guid.NewGuid(),
        };
    }
}
