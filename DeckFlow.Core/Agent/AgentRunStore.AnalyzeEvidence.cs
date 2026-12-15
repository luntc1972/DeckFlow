using System.Globalization;
using System.Text.Json;

namespace DeckFlow.Core.Agent;

public sealed partial class AgentRunStore
{
    internal AgentRunStoreResult<AgentAnalyzeStoredEvidence> ReadAnalyzeEvidence(
        string runId, AgentRunState snapshot, IReadOnlyDictionary<Guid, AgentDeckRevision> revisions) =>
        WithRun(runId, (runDirectory, _) =>
        {
            var observations = snapshot.Reservations.Where(reservation => reservation.Operation == AgentOperation.Observe
                && reservation.Status is AgentReservationStatus.Succeeded or AgentReservationStatus.Failed)
                .Select((reservation, index) => (reservation.ReservationId, index))
                .ToDictionary(entry => entry.ReservationId, entry => entry.index);
            var goals = new Dictionary<Guid, Dictionary<int, AgentEvidence<AgentGoalObservation>>>();
            var packages = new Dictionary<Guid, AgentEvidence<AgentComboInventory>>();
            var goldfish = new Dictionary<Guid, AgentEvidence<AgentGoldfishResult>>();
            var sealedSource = snapshot.RunSpec.Authorization.KnowledgeSource == AgentProvider.Local ? "local" : "prod";
            foreach (var hash in snapshot.RevisionPreviews.Values)
            {
                var preview = LoadRevisionArtifact<AgentRevisionPreview>(runDirectory, hash);
                ReadPreviewEvidence(preview.Baseline);
                ReadPreviewEvidence(preview.Candidate);
            }

            if (observations.Count == 0)
            {
                return AgentRunStoreResult<AgentAnalyzeStoredEvidence>.Success(new(goals, packages, goldfish));
            }

            foreach (var hash in snapshot.BlobHashes)
            {
                var bytes = ReadVerifiedBlob(BlobPath(runDirectory, hash), hash);
                if (bytes is null)
                {
                    continue;
                }

                using var document = JsonDocument.Parse(bytes);
                var blob = document.RootElement;
                if (blob.ValueKind != JsonValueKind.Object || !blob.TryGetProperty("evidenceId", out var evidenceId)
                    || evidenceId.ValueKind != JsonValueKind.String || !evidenceId.TryGetGuid(out var id)
                    || !observations.ContainsKey(id))
                {
                    continue;
                }

                var envelope = blob.Deserialize<AgentEvidence<JsonElement>>(JsonOptions);
                if (envelope is null || !revisions.TryGetValue(envelope.DeckRevisionId, out var revision)
                    || envelope.IntentRevisionId != revision.IntentRevisionId || envelope.Fingerprint.Source != sealedSource)
                {
                    continue;
                }

                var versionId = revision.RevisionId;
                if (envelope.Tool == "goldfish")
                {
                    KeepLatest(goldfish, versionId, blob.Deserialize<AgentEvidence<AgentGoldfishResult>>(JsonOptions)!);
                }
                else if (envelope.Provider == AgentProvider.Spellbook && envelope.ComboInventory is { } inventory)
                {
                    KeepLatest(packages, versionId, new AgentEvidence<AgentComboInventory>
                    {
                        SchemaVersion = envelope.SchemaVersion,
                        EvidenceId = id,
                        ReusedEvidenceId = envelope.ReusedEvidenceId,
                        Tool = envelope.Tool,
                        Provider = envelope.Provider,
                        DeckRevisionId = versionId,
                        IntentRevisionId = revision.IntentRevisionId,
                        ParameterHash = envelope.ParameterHash,
                        Settings = envelope.Settings,
                        SolverVersion = envelope.SolverVersion,
                        ObservedAt = envelope.ObservedAt,
                        Fingerprint = envelope.Fingerprint,
                        Status = envelope.Status,
                        Freshness = envelope.Freshness,
                        Completeness = envelope.Completeness,
                        Result = inventory
                    });
                }
                else if (int.TryParse(envelope.Settings.Parameters.GetValueOrDefault("goalIndex"), NumberStyles.None,
                             CultureInfo.InvariantCulture, out var index))
                {
                    AddGoal(versionId, index, blob.Deserialize<AgentEvidence<AgentGoalObservation>>(JsonOptions)!);
                }
            }

            return AgentRunStoreResult<AgentAnalyzeStoredEvidence>.Success(new(goals, packages, goldfish));

            void ReadPreviewEvidence(AgentEvaluationRevision assessment)
            {
                var versionId = assessment.Revision.RevisionId;
                if (!revisions.TryGetValue(versionId, out var version))
                {
                    return;
                }

                // Why: The eligibility merge supplies current measurements and judgments by revision ID.
                foreach (var (index, observation) in assessment.CallerGoalEvidence ?? assessment.GoalEvidence)
                {
                    if (MatchesRevision(observation, version))
                    {
                        AddGoal(versionId, index, observation);
                    }
                }
                if (assessment.PackageEvidence is { } package && MatchesRevision(package, version))
                {
                    KeepLatest(packages, versionId, package);
                }
            }

            bool MatchesRevision<T>(AgentEvidence<T> observation, AgentDeckRevision version) =>
                observation.DeckRevisionId == version.RevisionId && observation.IntentRevisionId == version.IntentRevisionId
                && observation.Fingerprint.Source == sealedSource;

            void AddGoal(Guid versionId, int index, AgentEvidence<AgentGoalObservation> observation)
            {
                if (index < 0 || index >= snapshot.RunSpec.Goals.Count
                    || observation.Tool.Contains("goldfish", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                if (!goals.TryGetValue(versionId, out var versionGoals))
                {
                    versionGoals = new Dictionary<int, AgentEvidence<AgentGoalObservation>>();
                    goals.Add(versionId, versionGoals);
                }
                // Why: Explicit observations supersede preview evidence in reservation order, even when timestamps tie.
                if (!versionGoals.TryGetValue(index, out var previous))
                {
                    versionGoals.Add(index, observation);
                    return;
                }

                var order = observations.GetValueOrDefault(observation.EvidenceId, -1);
                var previousOrder = observations.GetValueOrDefault(previous.EvidenceId, -1);
                if (order > previousOrder || (order == previousOrder && observation.ObservedAt >= previous.ObservedAt))
                {
                    versionGoals[index] = observation;
                }
            }
        });

    private static void KeepLatest<TKey, T>(Dictionary<TKey, AgentEvidence<T>> observations, TKey key, AgentEvidence<T> evidence)
        where TKey : notnull
    {
        if (!observations.TryGetValue(key, out var previous) || evidence.ObservedAt >= previous.ObservedAt)
        {
            observations[key] = evidence;
        }
    }
}
