using System.Text.Json;

namespace DeckFlow.Core.Agent;

/// <summary>Converts stored observations to package evidence.</summary>
public static class AgentPackageEvidence
{
    /// <summary>Copies the stored observation provenance into a typed package evidence envelope.</summary>
    public static AgentEvidence<AgentComboInventory> FromObservation(
        AgentEvidence<JsonElement> observation, AgentComboInventory inventory) =>
        new()
        {
            SchemaVersion = observation.SchemaVersion,
            EvidenceId = observation.EvidenceId,
            ReusedEvidenceId = observation.ReusedEvidenceId,
            Tool = observation.Tool,
            Provider = observation.Provider,
            DeckRevisionId = observation.DeckRevisionId,
            IntentRevisionId = observation.IntentRevisionId,
            ParameterHash = observation.ParameterHash,
            DeckHash = observation.DeckHash,
            Settings = observation.Settings,
            SolverVersion = observation.SolverVersion,
            ObservedAt = observation.ObservedAt,
            Fingerprint = observation.Fingerprint,
            Status = observation.Status,
            Freshness = observation.Freshness,
            Completeness = observation.Completeness,
            Result = inventory
        };
}
