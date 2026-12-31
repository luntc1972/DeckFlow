using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>Authoritative, versioned state for a single agent run.</summary>
public sealed record AgentRunState
{
    /// <summary>Gets the latest goal measurements keyed by revision ID and sealed goal index.</summary>
    public IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> GoalMeasurements { get; init; } =
        new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>();

    /// <summary>Gets the latest strategic judgments keyed by revision ID and sealed goal index.</summary>
    public IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentRecordedStrategicJudgment>> GoalJudgments { get; init; } =
        new Dictionary<Guid, IReadOnlyDictionary<int, AgentRecordedStrategicJudgment>>();

    /// <summary>Gets the write-ahead reservations, including charges with no recorded outcome.</summary>
    public IReadOnlyList<AgentReservation> Reservations { get; init; } = Array.Empty<AgentReservation>();

    /// <summary>Source configuration bound when the first observation is reserved.</summary>
    public AgentObservationSourceContext? ObservationSource { get; init; }

    /// <summary>Append-only observation failures and partial outcomes.</summary>
    public IReadOnlyList<AgentObservationHealth> ObservationHealth { get; init; } = Array.Empty<AgentObservationHealth>();

    /// <summary>Cache keys mapped to immutable evidence blob hashes.</summary>
    public IReadOnlyDictionary<string, string> ObservationCache { get; init; } = new Dictionary<string, string>();

    /// <summary>Gets the initial revision identifier, when recorded explicitly.</summary>
    public Guid? InitialRevisionId { get; init; }

    /// <summary>Gets the immutable snapshot blob hashes keyed by revision identifier.</summary>
    public IReadOnlyDictionary<Guid, string> RevisionHashes { get; init; } = new Dictionary<Guid, string>();

    /// <summary>Gets the lineage of indexed analyze versions by revision identifier.</summary>
    public IReadOnlyDictionary<Guid, AgentAnalyzeVersion> AnalyzeVersions { get; init; } = new Dictionary<Guid, AgentAnalyzeVersion>();

    /// <summary>Gets the inferred card intent revisions in commit order.</summary>
    public IReadOnlyList<AgentIntentRevision> IntentRevisions { get; init; } = Array.Empty<AgentIntentRevision>();

    /// <summary>Gets the decisions in commit order.</summary>
    public IReadOnlyList<AgentRunDecision> Decisions { get; init; } = Array.Empty<AgentRunDecision>();

    /// <summary>Gets the persisted final selection, if any.</summary>
    public AgentRunFinalization? Finalization { get; init; }

    /// <summary>Gets the current immutable preview blob for each normalized change-set hash.</summary>
    public IReadOnlyDictionary<string, string> RevisionPreviews { get; init; } = new Dictionary<string, string>();

    /// <summary>Gets Build preview IDs in the order their previews were first stored.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? BuildPreviewOrder { get; init; }

    /// <summary>Gets the ordered ruling save records, when the run has recorded a save.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AgentRulingSaveRecord>? RulingSaves { get; init; }

    /// <summary>The schema version of the persisted state.</summary>
    [JsonRequired]
    public int SchemaVersion { get; init; } = 1;

    /// <summary>The generated run identifier.</summary>
    public required Guid RunId { get; init; }

    /// <summary>The sealed specification that governs the run.</summary>
    public required AgentRunSpec RunSpec { get; init; }

    /// <summary>The currently selected deck revision.</summary>
    public required Guid CurrentRevisionId { get; init; }

    /// <summary>Lowercase SHA-256 hashes of immutable JSON blobs referenced by this commit.</summary>
    [JsonRequired]
    public IReadOnlyList<string> BlobHashes { get; init; } = Array.Empty<string>();

    /// <summary>Gets the immutable catalog extension hashes in the order they were appended.</summary>
    public IReadOnlyList<string> CatalogExtensionHashes { get; init; } = Array.Empty<string>();

    /// <summary>The time of the last successful state commit.</summary>
    [JsonRequired]
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>Reserved for additional versioned runtime state.</summary>
    public JsonElement? Runtime { get; init; }

    /// <summary>Returns a read-only model of the sealed and inferred card intents in this state.</summary>
    public AgentIntentModel GetIntentModel() => new(RunSpec, IntentRevisions);

    /// <summary>Returns total charges across all reservation outcomes.</summary>
    public AgentCost GetChargedCost() => new()
    {
        Observations = Reservations.Sum(reservation => reservation.Cost.Observations),
        Proposals = Reservations.Sum(reservation => reservation.Cost.Proposals),
        AcceptedRevisions = Reservations.Sum(reservation => reservation.Cost.AcceptedRevisions),
    };

    /// <summary>Compares state, including goal data, preview entries, ruling saves, and analyze versions by content.</summary>
    public bool Equals(AgentRunState? other) =>
        other is not null &&
        GoalDataEquals(GoalMeasurements, other.GoalMeasurements) &&
        GoalDataEquals(GoalJudgments, other.GoalJudgments) &&
        object.Equals(Reservations, other.Reservations) &&
        ObservationSource == other.ObservationSource &&
        object.Equals(ObservationHealth, other.ObservationHealth) &&
        object.Equals(ObservationCache, other.ObservationCache) &&
        InitialRevisionId == other.InitialRevisionId &&
        object.Equals(RevisionHashes, other.RevisionHashes) &&
        object.Equals(IntentRevisions, other.IntentRevisions) &&
        object.Equals(Decisions, other.Decisions) &&
        Finalization == other.Finalization &&
        RevisionPreviews.OrderBy(preview => preview.Key, StringComparer.Ordinal)
            .SequenceEqual(other.RevisionPreviews.OrderBy(preview => preview.Key, StringComparer.Ordinal)) &&
        (BuildPreviewOrder ?? []).SequenceEqual(other.BuildPreviewOrder ?? [], StringComparer.Ordinal) &&
        (RulingSaves is null
            ? other.RulingSaves is null
            : other.RulingSaves is not null && RulingSaves.SequenceEqual(other.RulingSaves)) &&
        AnalyzeVersions.OrderBy(version => version.Key)
            .SequenceEqual(other.AnalyzeVersions.OrderBy(version => version.Key)) &&
        SchemaVersion == other.SchemaVersion &&
        RunId == other.RunId &&
        RunSpec == other.RunSpec &&
        CurrentRevisionId == other.CurrentRevisionId &&
        object.Equals(BlobHashes, other.BlobHashes) &&
        object.Equals(CatalogExtensionHashes, other.CatalogExtensionHashes) &&
        UpdatedAt == other.UpdatedAt &&
        Nullable.Equals(Runtime, other.Runtime);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        AddGoalDataHash(ref hash, GoalMeasurements);
        AddGoalDataHash(ref hash, GoalJudgments);
        hash.Add(Reservations);
        hash.Add(ObservationSource);
        hash.Add(ObservationHealth);
        hash.Add(ObservationCache);
        hash.Add(InitialRevisionId);
        hash.Add(RevisionHashes);
        hash.Add(IntentRevisions);
        hash.Add(Decisions);
        hash.Add(Finalization);
        foreach (var preview in RevisionPreviews.OrderBy(preview => preview.Key, StringComparer.Ordinal))
        {
            hash.Add(preview);
        }

        foreach (var previewId in BuildPreviewOrder ?? [])
        {
            hash.Add(previewId, StringComparer.Ordinal);
        }

        foreach (var version in AnalyzeVersions.OrderBy(version => version.Key))
        {
            hash.Add(version);
        }

        foreach (var save in RulingSaves ?? [])
        {
            hash.Add(save);
        }

        hash.Add(SchemaVersion);
        hash.Add(RunId);
        hash.Add(RunSpec);
        hash.Add(CurrentRevisionId);
        hash.Add(BlobHashes);
        hash.Add(CatalogExtensionHashes);
        hash.Add(UpdatedAt);
        hash.Add(Runtime);
        return hash.ToHashCode();
    }

    private static bool GoalDataEquals<T>(
        IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, T>> left,
        IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, T>> right) =>
        left.Count == right.Count && left.OrderBy(revision => revision.Key)
            .Zip(right.OrderBy(revision => revision.Key))
            .All(pair => pair.First.Key == pair.Second.Key
                && pair.First.Value.OrderBy(goal => goal.Key).SequenceEqual(pair.Second.Value.OrderBy(goal => goal.Key)));

    private static void AddGoalDataHash<T>(ref HashCode hash, IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, T>> data)
    {
        hash.Add(data.Count);
        foreach (var revision in data.OrderBy(revision => revision.Key))
        {
            hash.Add(revision.Key);
            hash.Add(revision.Value.Count);
            foreach (var goal in revision.Value.OrderBy(goal => goal.Key))
            {
                hash.Add(goal);
            }
        }
    }
}
