using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent.Fixtures;

internal static class AgentAnalyzeWorkflowFixture
{
    internal static AgentGoal RoleGoal(decimal? floor = null) => new()
    {
        Kind = AgentGoalKind.RoleCount,
        Subject = "ramp",
        Unit = AgentGoalUnit.Count,
        Priority = 1,
        Direction = AgentGoalDirection.Increase,
        IsHard = floor.HasValue,
        Floor = floor
    };

    internal static Guid Record<T>(AgentRunStore store, string runId, AgentDeckRevision revision, T result, string tool,
        AgentToolSettings settings, string parameterHash = "fixture-v1", AgentComboInventory? inventory = null)
    {
        var reservation = Value(store.Reserve(runId, AgentOperation.Observe));
        var evidence = Evidence(revision, result, tool, settings, parameterHash) with
        {
            EvidenceId = reservation.ReservationId,
            ComboInventory = inventory,
            Provider = inventory is null ? AgentProvider.Local : AgentProvider.Spellbook,
            Status = inventory is null ? AgentEvidenceStatus.Available : AgentEvidenceStatus.Partial,
            Completeness = inventory is null ? AgentEvidenceCompleteness.Complete : AgentEvidenceCompleteness.Partial
        };
        Value(store.CompleteObservation(runId, reservation.ReservationId, AgentReservationStatus.Succeeded, evidence, null, []));
        return evidence.EvidenceId;
    }

    internal static AgentEvidence<T> Evidence<T>(AgentDeckRevision revision, T result, string tool, AgentToolSettings settings,
        string parameterHash = "fixture-v1") => new()
        {
            EvidenceId = revision.RevisionId,
            Tool = tool,
            Provider = AgentProvider.Local,
            DeckRevisionId = revision.RevisionId,
            IntentRevisionId = revision.IntentRevisionId,
            ParameterHash = parameterHash,
            Settings = settings,
            ObservedAt = Now,
            Fingerprint = new AgentSourceFingerprint { Source = "local", LocalContentHash = new string('a', 64) },
            Status = AgentEvidenceStatus.Available,
            Freshness = AgentEvidenceFreshness.Fresh,
            Completeness = AgentEvidenceCompleteness.Complete,
            Result = result
        };

    internal static AgentGoldfishResult Simulate(
        AgentDeckRevision revision, AgentRequiredPackage package, AgentGoldfishSettings settings)
    {
        var deck = revision.Entries.Select(card =>
        {
            var land = card.CardId == Island;
            var facts = new AgentCardFacts
            {
                CardId = card.CardId,
                Name = land ? "Island" : $"Fixture {card.CardId:D}",
                TypeLine = land ? "Basic Land — Island" : "Artifact",
                ManaCost = land ? null : "{1}",
                OracleText = land ? "{T}: Add {U}." : ""
            };
            return new AgentGoldfishDeckCard(card.CardId, card.Quantity, facts, AgentGoldfishEffectParser.Parse(facts), false);
        }).ToArray();
        return AgentGoldfishSimulator.Simulate(deck, [AgentWorkflowFixture.Commander], package, settings, revision.RevisionId.ToString("D"));
    }

    internal static async Task<JsonElement> AssertOkAsync(Task<(int Code, JsonElement Output)> command)
    {
        var (code, output) = await command;
        Assert.True(code == AgentCommandExitCodes.Ok, output.GetRawText());
        return output;
    }

    internal static async Task AssertErrorAsync(Task<(int Code, JsonElement Output)> command, AgentErrorCode error)
    {
        var (code, output) = await command;
        Assert.NotEqual(AgentCommandExitCodes.Ok, code);
        Assert.Equal(error.ToString(), output.GetProperty("error").GetProperty("code").GetString());
    }
}
