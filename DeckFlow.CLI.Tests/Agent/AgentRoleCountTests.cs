using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Tests.Agent.Fixtures;
using DeckFlow.Web.Services.CutLab;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentRoleCountTests
{
    [Fact]
    public void RoleCount_CountsQuantitiesForSubjectRole()
    {
        var revision = new AgentDeckRevision { Entries = [Card(Id(1), 2), Card(Id(2), 3)] };
        var assignments = new Dictionary<Guid, AgentRoleCountCardAssignment>
        {
            [Id(1)] = Resolved("draw", "recursion"),
            [Id(2)] = new() { Resolved = true, Roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "DRAW" } }
        };

        var result = AgentRoleCountMeasure.Measure(revision, assignments, true, true, "draw");

        Assert.Equal(2m, result.Value);
        Assert.Null(result.OmissionReason);
    }

    [Fact]
    public void RoleCount_CommanderCounted()
    {
        var result = Count(Card(AgentWorkflowFixture.Commander, zone: AgentZone.CommandZone), Resolved("draw"), "draw");

        Assert.Equal(1m, result.Value);
        Assert.Null(result.OmissionReason);
    }

    [Fact]
    public void RoleCount_FloorlessRoleCounted()
    {
        var result = Count(Card(Id(1)), Resolved("recursion"), "recursion");

        Assert.Equal(1m, result.Value);
        Assert.Null(result.OmissionReason);
    }

    [Fact]
    public void RoleCount_ResolvedNoRole_Zero()
    {
        var result = Count(Card(Id(1), 3), Resolved(), "draw");

        Assert.Equal(0m, result.Value);
        Assert.Null(result.OmissionReason);
    }

    [Fact]
    public void RoleCount_UnresolvedCard_Omitted()
    {
        var revision = new AgentDeckRevision { Entries = [Card(Id(1), 2), Card(Id(2))] };
        var assignments = new Dictionary<Guid, AgentRoleCountCardAssignment>
        {
            [Id(1)] = Resolved("draw"),
            [Id(2)] = Resolved("draw") with { Resolved = false }
        };

        var unresolved = AgentRoleCountMeasure.Measure(revision, assignments, true, true, "draw");
        assignments.Remove(Id(2));
        var missing = AgentRoleCountMeasure.Measure(revision, assignments, true, true, "draw");

        Assert.Null(unresolved.Value);
        Assert.Contains("could not be resolved", Assert.IsType<string>(unresolved.OmissionReason));
        Assert.Null(missing.Value);
        Assert.Contains("missing from the role assignment", Assert.IsType<string>(missing.OmissionReason));
    }

    [Fact]
    public void RoleCount_CategoryLookupFailed_Omitted()
    {
        var revision = new AgentDeckRevision { Entries = [Card(Id(1))] };
        var assignments = new Dictionary<Guid, AgentRoleCountCardAssignment> { [Id(1)] = Resolved("draw") };

        var unavailable = AgentRoleCountMeasure.Measure(revision, assignments, false, true, "draw");
        var failed = AgentRoleCountMeasure.Measure(revision, assignments, true, false, "draw");
        var spec = new AgentRunSpec { Goals = [Goal("draw")] };
        var measurement = AgentRoleCountMeasure.CreateMeasurement(spec, revision, 0, failed, "local-snapshot", Now, categoryLookupMode: "Legacy");

        Assert.Null(unavailable.Value);
        Assert.Equal("Category data was unavailable.", unavailable.OmissionReason);
        Assert.Null(failed.Value);
        Assert.Equal("Role assignment failed.", failed.OmissionReason);
        Assert.Null(measurement.Evidence);
        Assert.Equal(failed.OmissionReason, measurement.OmissionReason);
    }

    [Fact]
    public void RoleCount_Envelope_PassesCheckProblems()
    {
        const string localContentHash = "local-snapshot";
        var spec = new AgentRunSpec
        {
            Goals = [Goal("draw")],
            Authorization = new AgentRunAuthorization { KnowledgeSource = AgentProvider.Local },
            ToolSettings = new AgentToolSettings
            {
                Seed = 7351,
                Parameters = new Dictionary<string, string> { ["goalIndex"] = "19" }
            }
        };
        var baseline = new AgentDeckRevision { RevisionId = Id(11), IntentRevisionId = Id(13), Entries = [Card(Id(1))] };
        var candidate = baseline with { RevisionId = Id(12), BaseRevisionId = baseline.RevisionId, Entries = [Card(Id(1), 2)] };
        var request = new AgentEvaluationRequest
        {
            Spec = spec,
            Baseline = new AgentEvaluationRevision
            {
                Revision = baseline,
                Validation = new AgentDeckValidationResult
                {
                    Status = AgentDeckValidationStatus.Pass,
                    TotalCardCount = 1,
                    Failures = [],
                    Unknowns = []
                }
            },
            EvidenceWindowStart = Now.AddMinutes(-1),
            EvidenceWindowEnd = Now.AddMinutes(1)
        };
        var assignments = new Dictionary<Guid, AgentRoleCountCardAssignment> { [Id(1)] = Resolved("draw") };
        var before = EvidenceFor(baseline);
        var after = EvidenceFor(candidate);

        Assert.Empty(AgentEvaluationEvidence.CheckProblems(request, baseline, before));
        Assert.Empty(AgentEvaluationEvidence.CheckProblems(request, candidate, after));
        Assert.Null(AgentEvaluationEvidence.Compare(before, after));
        Assert.Equal(1m, before.Result?.Value);
        Assert.Equal(2m, after.Result?.Value);
        Assert.Equal("goal-role-count", after.Tool);
        Assert.Equal(AgentRoleCountMeasure.ProducerVersion, after.Fingerprint.LocalVersion);
        Assert.Equal(localContentHash, after.Fingerprint.LocalContentHash);
        Assert.Same(spec.ToolSettings, after.Settings);
        Assert.Single(after.Settings.Parameters);
        Assert.Equal("19", after.Settings.Parameters["goalIndex"]);

        AgentEvidence<AgentGoalObservation> EvidenceFor(AgentDeckRevision revision)
        {
            var result = AgentRoleCountMeasure.Measure(revision, assignments, true, true, "draw");
            var measurement = AgentRoleCountMeasure.CreateMeasurement(
                spec, revision, 0, result, localContentHash, Now, categoryLookupMode: "Legacy");
            Assert.Null(measurement.OmissionReason);
            return Assert.IsType<AgentEvidence<AgentGoalObservation>>(measurement.Evidence);
        }
    }

    [Fact]
    public void CreateMeasurement_CategoryLookupMode_HashIsStableAndDistinctByMode()
    {
        var spec = new AgentRunSpec { Goals = [Goal("draw")] };
        var revision = new AgentDeckRevision { Entries = [Card(Id(1))] };
        var result = new AgentRoleCountResult(1m);

        Assert.Equal(Hash("Legacy"), Hash("Legacy"));
        Assert.NotEqual(Hash("Legacy"), Hash("BoardRole"));

        string Hash(string mode)
        {
            var measurement = AgentRoleCountMeasure.CreateMeasurement(spec, revision, 0, result, "local-snapshot", Now, mode);
            return Assert.IsType<AgentEvidence<AgentGoalObservation>>(measurement.Evidence).ParameterHash;
        }
    }

    [Fact]
    public async Task Init_RoleCountUnknownOrWinconsSubject_Rejects()
    {
        using var run = new AgentPreviewResolutionFixture();
        foreach (var subject in new[] { "wincons", "not-a-role" })
        {
            var (code, output) = await run.InvokeInitAsync(Goal(subject));
            Assert.Equal(AgentCommandExitCodes.Rejected, code);
            Assert.Equal(nameof(AgentErrorCode.UnsupportedRoleCountSubject),
                output.GetProperty("error").GetProperty("code").GetString());
        }

        var (validCode, validOutput) = await run.InvokeInitAsync(Goal("draw"));
        Assert.True(validCode == AgentCommandExitCodes.Ok, validOutput.GetRawText());
    }

    [Fact]
    public void Init_RoleCountSubjects_MatchProducerSet()
    {
        Assert.True(AgentRoleCountSubjects.Supported.SetEquals(CutLabRoleKeys.Scorable.Where(role => role != "wincons")));
    }

    [Fact]
    public void Init_NoSubjectSet_NotValidated()
    {
        var goal = Goal("not-a-role");
        var spec = Assert.IsType<AgentRunSpec>(Initialize(Request(AgentMode.Tune, Deck(100)) with { Goals = [goal] }).Spec);

        Assert.Equal(goal.Subject, Assert.Single(spec.Goals).Subject);
    }

    private static AgentGoal Goal(string subject) =>
        new() { Kind = AgentGoalKind.RoleCount, Unit = AgentGoalUnit.Count, Subject = subject };

    private static AgentRoleCountCardAssignment Resolved(params string[] roles) =>
        new() { Resolved = true, Roles = new HashSet<string>(roles, StringComparer.Ordinal) };

    private static AgentRoleCountResult Count(AgentCardQuantity card, AgentRoleCountCardAssignment assignment, string subject) =>
        AgentRoleCountMeasure.Measure(new AgentDeckRevision { Entries = [card] },
            new Dictionary<Guid, AgentRoleCountCardAssignment> { [card.CardId] = assignment }, true, true, subject);
}
