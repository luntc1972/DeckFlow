using System.Text;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    /// <summary>Pins the names read by DeckFlow.Studio/Services/Agent/AgentStatusEnvelopeReader.cs so renames update both sides.</summary>
    [Fact]
    public async Task Status_Envelope_HasFieldsTheStudioAdapterReads()
    {
        const string flag = CutLabTagRoleMerger.OracleTagRolesFlagKey;
        using var run = new Fixture(observations: 1, goals:
        [
            AgentAnalyzeWorkflowFixture.RoleGoal(),
            new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }
        ], configureSpec: spec => spec with
        {
            ToolSettings = spec.ToolSettings with { FeatureFlags = new Dictionary<string, bool> { [flag] = true } }
        });
        await run.InitAsync();
        run.SpendObservation();

        var envelope = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status");
        AssertStatusKind(envelope, "runId", JsonValueKind.String);
        var data = envelope.GetProperty("data");
        AssertStatusKeys(data, "mode", "goals", "decklistRevisionId", "decklist", "goldfish", "proposals");
        AssertStatusKind(data, "mode", JsonValueKind.String);
        AssertStatusKind(data, "decklistRevisionId", JsonValueKind.String);
        foreach (var goal in PopulatedStatusArray(data, "goals"))
        {
            AssertStatusKeys(goal, "goalIndex", "kind");
            AssertStatusKind(goal, "goalIndex", JsonValueKind.Number);
            AssertStatusKind(goal, "kind", JsonValueKind.String);
        }

        foreach (var card in PopulatedStatusArray(data, "decklist"))
        {
            AssertStatusKeys(card, "cardId", "name", "quantity", "zone");
            AssertStatusKind(card, "cardId", JsonValueKind.String);
            AssertStatusKind(card, "name", JsonValueKind.String, JsonValueKind.Null);
            AssertStatusKind(card, "quantity", JsonValueKind.Number);
            AssertStatusKind(card, "zone", JsonValueKind.String);
        }

        var goldfish = data.GetProperty("goldfish");
        AssertStatusKeys(goldfish, "isValid", "rejection");
        AssertStatusKind(goldfish, "isValid", JsonValueKind.True, JsonValueKind.False);
        AssertStatusKind(goldfish, "rejection", JsonValueKind.Null, JsonValueKind.Object);

        var status = envelope.GetProperty("status");
        AssertStatusKeys(status, "state", "currentRevisionId", "selectedRevisionId", "budget", "deadline",
            "enabledFlags", "evidence", "unmetRequirements", "unverifiedGates");
        AssertStatusKind(status, "state", JsonValueKind.String);
        AssertStatusKind(status, "currentRevisionId", JsonValueKind.String);
        AssertStatusKind(status, "selectedRevisionId", JsonValueKind.String, JsonValueKind.Null);
        AssertStatusKind(status, "deadline", JsonValueKind.String);
        AssertStatusKind(status, "unverifiedGates", JsonValueKind.Null, JsonValueKind.Array);
        Assert.Contains(flag, PopulatedStatusStrings(status, "enabledFlags"));

        var budget = status.GetProperty("budget");
        AssertStatusKeys(budget, "limits", "used", "remaining", "exhaustedCounters");
        Assert.Contains(nameof(AgentBudget.Observations), PopulatedStatusStrings(budget, "exhaustedCounters"));
        foreach (var name in new[] { "limits", "used", "remaining" })
        {
            var counters = budget.GetProperty(name);
            AssertStatusKeys(counters, "observations", "proposals", "acceptedRevisions", "duration");
            AssertStatusKind(counters, "observations", JsonValueKind.Number);
            AssertStatusKind(counters, "proposals", JsonValueKind.Number);
            AssertStatusKind(counters, "acceptedRevisions", JsonValueKind.Number);
            AssertStatusKind(counters, "duration", JsonValueKind.String);
        }

        var evidence = status.GetProperty("evidence");
        AssertStatusKeys(evidence, "cachedObservations", "observationHealth");
        AssertStatusKind(evidence, "cachedObservations", JsonValueKind.Number);
        AssertStatusKind(evidence, "observationHealth", JsonValueKind.Array);
        foreach (var unmet in PopulatedStatusArray(status, "unmetRequirements"))
        {
            AssertStatusUnmetRequirement(unmet, evaluated: false);
        }

        // Gate and rejection members are shared Core records serialized and deserialized with the same options.
    }

    /// <summary>Pins evaluated requirement names read by DeckFlow.Studio/Services/Agent/AgentStatusEnvelopeReader.cs so renames update both sides.</summary>
    [Fact]
    public async Task Status_EvaluatedUnmetRequirement_HasFieldsTheStudioAdapterReads()
    {
        var envelope = await StatusAfterStrategicPreviewAsync(1, new AgentStrategicJudgment
        {
            Assessment = AgentQualitativeAssessment.Neutral,
            Reason = "One engine outlet."
        });
        foreach (var unmet in PopulatedStatusArray(envelope.GetProperty("status"), "unmetRequirements"))
        {
            AssertStatusUnmetRequirement(unmet, evaluated: true);
        }
    }

    /// <summary>Pins observation health names read by DeckFlow.Studio/Services/Agent/AgentStatusEnvelopeReader.cs so renames update both sides.</summary>
    [Fact]
    public async Task Status_ObservationHealth_HasFieldsTheStudioAdapterReads()
    {
        var transport = new CandidateTransport(Page());
        using var run = CandidateRun(transport);
        await run.InitAsync();

        AgentObservationSession Session(AgentRunStore store, string runId, string root) =>
            new(store, runId, root, root, run.Clock, _ => null, async (_, _, budget, token) =>
            {
                var options = new AgentToolHostOptions(AgentKnowledgeSource.Local, root, root, Api: null);
                using var host = AgentToolHost.Build(options, budget, run.State.RunSpec.ToolSettings.FeatureFlags,
                    needsLocalKnowledge: false);
                using var client = host.GetRequiredService<IHttpClientFactory>().CreateClient("edhrec");
                await client.GetStringAsync("https://outside.example/pages/commanders/fixture-commander.json", token);
                return new AgentToolEnvelope
                {
                    Ok = true,
                    Tool = "candidates",
                    KnowledgeSource = "local",
                    Data = new ObservedCandidates { Sources = [], Note = "No candidates." }
                };
            }, transportHandlerFactory: () => transport);

        var error = await Assert.ThrowsAsync<AgentCommandException>(() => ObserveCandidatesDirectAsync(run, Session));
        Assert.Equal(AgentErrorCode.ObservationFailed, error.Code);
        Assert.Equal(AgentObservationRequestBudget.BlockedRequestReason, Assert.Single(run.State.ObservationHealth).Reason);
        Assert.Empty(transport.Requests);

        var envelope = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status");
        var evidence = envelope.GetProperty("status").GetProperty("evidence");
        var health = Assert.Single(PopulatedStatusArray(evidence, "observationHealth"));
        AssertStatusKeys(health, "tool", "source", "status", "observedAt", "reason");
        foreach (var field in health.EnumerateObject())
        {
            Assert.Equal(JsonValueKind.String, field.Value.ValueKind);
        }
    }

    /// <summary>Checks the reply size for envelopes with names read by DeckFlow.Studio/Services/Agent/AgentStatusEnvelopeReader.cs so renames update both sides.</summary>
    [Fact]
    public async Task Envelopes_FixtureRun_StayUnderOneMebibyte()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var status = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status");
        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, removes: [Card(Cut)]), "preview", run.RunId), "preview");
        var apply = AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId")), "apply");

        foreach (var envelope in new[] { status, preview, apply })
        {
            var bytes = Encoding.UTF8.GetByteCount(envelope.GetRawText());
            Assert.True(bytes < 1_048_576, $"The {Text(envelope, "command")} envelope contains {bytes} bytes.");
        }
    }

    private static void AssertStatusKeys(JsonElement value, params string[] keys)
    {
        Assert.Equal(JsonValueKind.Object, value.ValueKind);
        Assert.Equal(keys.Order(StringComparer.Ordinal), value.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
    }

    private static void AssertStatusKind(JsonElement value, string name, params JsonValueKind[] kinds) =>
        Assert.Contains(value.GetProperty(name).ValueKind, kinds);

    private static JsonElement[] PopulatedStatusArray(JsonElement value, string name)
    {
        AssertStatusKind(value, name, JsonValueKind.Array);
        var entries = value.GetProperty(name).EnumerateArray().ToArray();
        Assert.NotEmpty(entries);
        return entries;
    }

    private static IEnumerable<string?> PopulatedStatusStrings(JsonElement value, string name) =>
        PopulatedStatusArray(value, name).Select(item =>
        {
            Assert.Equal(JsonValueKind.String, item.ValueKind);
            return item.GetString();
        }).ToArray();

    private static void AssertStatusUnmetRequirement(JsonElement unmet, bool evaluated)
    {
        string[] keys = ["goalIndex", "kind", "status", "reason"];
        AssertStatusKeys(unmet, evaluated ? [.. keys, "meetsBounds"] : keys);
        AssertStatusKind(unmet, "goalIndex", JsonValueKind.Number);
        AssertStatusKind(unmet, "kind", JsonValueKind.String);
        AssertStatusKind(unmet, "status", JsonValueKind.String);
        AssertStatusKind(unmet, "reason", JsonValueKind.String);
        if (evaluated)
        {
            AssertStatusKind(unmet, "meetsBounds", JsonValueKind.True, JsonValueKind.False, JsonValueKind.Null);
        }
    }
}
