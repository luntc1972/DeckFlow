using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Checks the Studio mapping of the CLI status contract.</summary>
public sealed class AgentStatusEnvelopeReaderTests
{
    private static readonly Guid RunId = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid RevisionId = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid SelectedId = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly Guid CardId = Guid.Parse("30000000-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset Deadline = new(2026, 12, 21, 15, 0, 0, TimeSpan.Zero);

    private const string Reply = """
        {
          "schemaVersion": 1,
          "command": "status",
          "ok": true,
          "runId": "10000000-0000-0000-0000-000000000001",
          "revisionId": "20000000-0000-0000-0000-000000000001",
          "baseRevisionId": null,
          "previewId": null,
          "data": {
            "mode": "Tune",
            "goals": [{"goalIndex": 0, "kind": "RoleCount"}, {"goalIndex": 1, "kind": "StrategicAssessment"}],
            "decklistRevisionId": "20000000-0000-0000-0000-000000000001",
            "decklist": [{"cardId": "30000000-0000-0000-0000-000000000001", "name": "Island", "quantity": 3, "zone": "MainDeck"}],
            "goldfish": {"isValid": false, "rejection": {"reason": "Missing", "parameterName": "turns"}}
          },
          "status": {
            "state": "Finalized",
            "currentRevisionId": "20000000-0000-0000-0000-000000000001",
            "selectedRevisionId": "20000000-0000-0000-0000-000000000002",
            "budget": {
              "limits": {"observations": 1, "proposals": 4, "acceptedRevisions": 3, "duration": "01:00:00"},
              "used": {"observations": 1, "proposals": 2, "acceptedRevisions": 1, "duration": "00:10:00"},
              "remaining": {"observations": 0, "proposals": 2, "acceptedRevisions": 2, "duration": "00:50:00"},
              "exhaustedCounters": ["Observations"]
            },
            "deadline": "2026-12-21T15:00:00+00:00",
            "enabledFlags": ["analysis.cut-lab.oracle-tag-roles"],
            "evidence": {
              "cachedObservations": 2,
              "observationHealth": [{"tool": "candidates", "source": "Edhrec", "status": "Unavailable", "observedAt": "2026-12-21T14:50:00+00:00"}]
            },
            "unmetRequirements": [
              {"goalIndex": 0, "kind": "RoleCount", "status": "Unknown", "reason": "No stored evaluation verifies this goal."},
              {"goalIndex": 1, "kind": "StrategicAssessment", "status": "Assessed", "reason": "One engine outlet.", "meetsBounds": false}
            ],
            "unverifiedGates": [{"status": "Unknown", "reason": "Missing evidence.", "validationReason": null, "errorCode": null, "goalIndex": 0}]
          },
          "error": null
        }
        """;

    /// <summary>Checks all mapped values, including budgets, evidence, and caller-supplied metadata.</summary>
    [Fact]
    public void ReadStatus_CompleteStatusEnvelope_MapsRunStatus()
    {
        var result = Assert.IsType<AgentRunStatus>(ReadStatus(Envelope()));
        Assert.Equal(RunId, result.RunId);
        Assert.Equal(AgentMode.Tune, result.Mode);
        Assert.Equal(AgentPoolMode.ApprovedList, result.Pool);
        Assert.Equal(AgentProvider.Local, result.KnowledgeSource);
        Assert.Collection(result.Goals,
            goal => Assert.Equal(new AgentRunGoalSummary { GoalIndex = 0, Kind = AgentGoalKind.RoleCount }, goal),
            goal => Assert.Equal(new AgentRunGoalSummary { GoalIndex = 1, Kind = AgentGoalKind.StrategicAssessment }, goal));
        Assert.Equal(RevisionId, result.DecklistRevisionId);
        Assert.Equal(new AgentRunDeckEntry { CardId = CardId, Name = "Island", Quantity = 3, Zone = AgentZone.MainDeck },
            Assert.Single(result.Decklist));
        Assert.False(result.Goldfish.IsValid);
        Assert.Equal(new AgentGoldfishSettingsRejection(AgentGoldfishSettingsRejectionReason.Missing, "turns"),
            result.Goldfish.Rejection);

        var summary = result.Status;
        Assert.Equal(AgentWorkbenchRunState.Finalized, summary.State);
        Assert.Equal(RevisionId, summary.CurrentRevisionId);
        Assert.Equal(SelectedId, summary.SelectedRevisionId);
        Assert.Equal(Deadline, summary.Deadline);
        Assert.Equal(new AgentBudgetCounterSnapshot { Limit = 1, Used = 1, Remaining = 0, Exhausted = true }, summary.Budget.Observations);
        Assert.Equal(new AgentBudgetCounterSnapshot { Limit = 4, Used = 2, Remaining = 2 }, summary.Budget.Proposals);
        Assert.Equal(new AgentBudgetCounterSnapshot { Limit = 3, Used = 1, Remaining = 2 }, summary.Budget.AcceptedRevisions);
        Assert.Equal(TimeSpan.FromHours(1), summary.Budget.DurationLimit);
        Assert.Equal(TimeSpan.FromMinutes(10), summary.Budget.DurationUsed);
        Assert.Equal(TimeSpan.FromMinutes(50), summary.Budget.DurationRemaining);
        Assert.Equal("analysis.cut-lab.oracle-tag-roles", Assert.Single(summary.EnabledFlags));
        Assert.Equal(2, summary.CachedObservationCount);
        Assert.Equal(new AgentWorkbenchObservationHealth
        {
            Tool = "candidates",
            Source = AgentProvider.Edhrec,
            Status = AgentEvidenceStatus.Unavailable,
            ObservedAt = Deadline.AddMinutes(-10)
        }, Assert.Single(summary.ObservationHealth));
        Assert.Equal(2, summary.UnmetRequirements.Count);
        Assert.Equal(new AgentUnmetRequirement
        {
            GoalIndex = 1,
            Kind = AgentGoalKind.StrategicAssessment,
            Status = AgentGoalEvaluationStatus.Assessed,
            Reason = "One engine outlet.",
            MeetsBounds = false
        }, summary.UnmetRequirements[1]);
        Assert.Equal(new AgentEvaluationGate { Status = AgentEvaluationGateStatus.Unknown, Reason = "Missing evidence.", GoalIndex = 0 },
            Assert.Single(Assert.IsType<AgentEvaluationGate[]>(summary.UnverifiedGates)));
    }

    /// <summary>Checks that post-call status survives an unsuccessful CLI command.</summary>
    [Fact]
    public void ReadStatusSummary_FailureEnvelopeWithStatus_MapsSummary()
    {
        var failure = Envelope() with { Ok = false, Data = null, ErrorCode = "Rejected", ErrorMessage = "Rejected." };
        var summary = AgentStatusEnvelopeReader.ReadStatusSummary(failure.Status!.Value);
        Assert.Equal(RevisionId, Assert.IsType<AgentRunStatusSummary>(summary).CurrentRevisionId);
    }

    /// <summary>Checks that an unevaluated requirement keeps a nullable bounds result.</summary>
    [Fact]
    public void ReadStatus_UnmetRequirementWithoutMeetsBounds_MapsMeetsBoundsNull()
    {
        var result = Assert.IsType<AgentRunStatus>(ReadStatus(Envelope()));
        Assert.Equal(new AgentUnmetRequirement
        {
            GoalIndex = 0,
            Kind = AgentGoalKind.RoleCount,
            Status = AgentGoalEvaluationStatus.Unknown,
            Reason = "No stored evaluation verifies this goal."
        }, result.Status.UnmetRequirements[0]);
    }

    /// <summary>Checks the response to missing envelope data or status.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadStatus_MissingDataOrStatus_ReturnsNull(bool missingData)
    {
        var envelope = Envelope();
        Assert.Null(ReadStatus(missingData ? envelope with { Data = null } : envelope with { Status = null }));
    }

    /// <summary>Checks that an unknown state is unreadable.</summary>
    [Theory]
    [InlineData("Paused")]
    [InlineData("1")]
    public void ReadStatus_InvalidState_ReturnsNull(string state)
    {
        var envelope = Envelope(Reply.Replace("\"Finalized\"", $"\"{state}\"", StringComparison.Ordinal));
        Assert.Null(AgentStatusEnvelopeReader.ReadStatusSummary(envelope.Status!.Value));
        Assert.Null(ReadStatus(envelope));
    }

    /// <summary>Checks that enum fields accept only defined names, including nested enum fields.</summary>
    [Theory]
    [InlineData("\"Tune\"", "99")]
    [InlineData("\"Tune\"", "\"99\"")]
    [InlineData("\"Tune\"", "0")]
    [InlineData("\"Tune\"", "\"0\"")]
    [InlineData("\"Tune\"", "\"UndefinedMode\"")]
    [InlineData("\"Finalized\"", "0")]
    [InlineData("\"RoleCount\"", "\"99\"")]
    [InlineData("\"MainDeck\"", "0")]
    [InlineData("\"Missing\"", "\"99\"")]
    [InlineData("\"Edhrec\"", "99")]
    [InlineData("\"Unavailable\"", "\"0\"")]
    [InlineData("\"Assessed\"", "99")]
    [InlineData("\"status\": \"Unknown\", \"reason\": \"Missing evidence.\"", "\"status\": 0, \"reason\": \"Missing evidence.\"")]
    public void ReadStatus_InvalidEnumValue_ReturnsNull(string field, string replacement)
    {
        var envelope = Envelope(Reply.Replace(field, replacement, StringComparison.Ordinal));

        Assert.Null(ReadStatus(envelope));
    }

    /// <summary>Checks that incomplete or mistyped payloads are unreadable.</summary>
    [Theory]
    [InlineData("\"quantity\": 3, ", "")]
    [InlineData("\"duration\": \"01:00:00\"", "\"duration\": \"invalid\"")]
    [InlineData("\"isValid\": false, ", "")]
    [InlineData(", \"rejection\": {\"reason\": \"Missing\", \"parameterName\": \"turns\"}", "")]
    public void ReadStatus_InvalidPayload_ReturnsNull(string field, string replacement)
    {
        Assert.Null(ReadStatus(Envelope(Reply.Replace(field, replacement, StringComparison.Ordinal))));
    }

    private static AgentRunStatus? ReadStatus(AgentCliEnvelope envelope) =>
        AgentStatusEnvelopeReader.ReadStatus(envelope, AgentPoolMode.ApprovedList, AgentProvider.Local);

    private static AgentCliEnvelope Envelope(string reply = Reply)
    {
        using var document = JsonDocument.Parse(reply);
        var root = document.RootElement;
        return new AgentCliEnvelope(AgentCliEnvelopeFamily.Agent, root.GetProperty("schemaVersion").GetInt32(),
            root.GetProperty("command").GetString()!, root.GetProperty("ok").GetBoolean(), root.GetProperty("runId").GetGuid(),
            root.GetProperty("previewId").GetString(), root.GetProperty("data").Clone(), root.GetProperty("status").Clone(),
            null, null, []);
    }
}
