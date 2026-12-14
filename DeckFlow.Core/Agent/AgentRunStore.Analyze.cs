namespace DeckFlow.Core.Agent;

public sealed partial class AgentRunStore
{
    private static void EnsureAnalyzeOperationAvailable(AgentRunState state)
    {
        if (state.RunSpec.Mode == AgentMode.Analyze)
        {
            throw new StoreException(AgentErrorCode.AnalyzeOperationUnavailable);
        }
    }

    /// <summary>Stores an imported snapshot as a child of the initial analyze revision and charges one proposal.</summary>
    public AgentRunStoreResult<AgentDeckRevision> ImportAnalyzeVersion(string runId, IReadOnlyList<AgentCardQuantity> entries,
        IReadOnlyDictionary<Guid, string> canonicalNames)
    {
        var opened = Open(runId);
        if (opened.Value is not { } state)
        {
            return AgentRunStoreResult<AgentDeckRevision>.Failure(opened.Error!.Value);
        }

        if (state.RunSpec.Mode != AgentMode.Analyze)
        {
            return AgentRunStoreResult<AgentDeckRevision>.Failure(AgentErrorCode.AnalyzeOperationUnavailable);
        }

        var snapshot = entries.ToArray();
        if (snapshot.Any(entry => entry is null || entry.CardId == Guid.Empty || entry.Quantity <= 0
            || entry.Zone is not (AgentZone.CommandZone or AgentZone.MainDeck)
            || !canonicalNames.ContainsKey(entry.CardId)))
        {
            return AgentRunStoreResult<AgentDeckRevision>.Failure(AgentErrorCode.InvalidRunInput);
        }

        var commanders = snapshot.Where(entry => entry.Zone == AgentZone.CommandZone).Select(entry => entry.CardId).ToHashSet();
        if (!commanders.SetEquals(state.RunSpec.Commanders.Select(commander => commander.CardId)))
        {
            return AgentRunStoreResult<AgentDeckRevision>.Failure(AgentErrorCode.ImportCommanderMismatch);
        }

        var initialId = InitialRevisionId(state);
        var initial = ReadRevision(runId, initialId);
        if (initial.Value is not { } parent)
        {
            return AgentRunStoreResult<AgentDeckRevision>.Failure(initial.Error!.Value);
        }

        AgentDeckRevision? imported = null;
        var reserved = Reserve(runId, AgentOperation.Preview, source: null, initialId, canonicalNames,
            complete: (runDirectory, reservedState, reservation) =>
            {
                imported = new AgentDeckRevision
                {
                    RevisionId = reservation.ReservationId,
                    BaseRevisionId = initialId,
                    Entries = snapshot,
                    DeckHash = RevisionContentHash(snapshot),
                    IntentRevisionId = parent.IntentRevisionId,
                    CreatedAt = reservation.CreatedAt
                };
                var indexed = StoreAnalyzeVersion(runDirectory, reservedState, imported, initialId, AgentAnalyzeVersionSource.Import);
                return WithCompletedReservation(indexed, imported.RevisionId, AgentReservationStatus.Succeeded);
            });

        return reserved.Error is { } error
            ? AgentRunStoreResult<AgentDeckRevision>.Failure(error) with { Diagnostic = reserved.Diagnostic }
            : AgentRunStoreResult<AgentDeckRevision>.Success(imported!);
    }

    private static void EnsureVersionTarget(AgentRunState state, Guid baseId)
    {
        if (state.RunSpec.Mode != AgentMode.Analyze)
        {
            EnsureCurrentRevision(state, baseId);
        }
        else if (baseId != InitialRevisionId(state) && !state.AnalyzeVersions.ContainsKey(baseId))
        {
            throw new StoreException(AgentErrorCode.RevisionNotFound);
        }
    }

    private AgentRunState StoreAnalyzeVersion(string runDirectory, AgentRunState state,
        AgentDeckRevision revision, Guid parentId, AgentAnalyzeVersionSource source)
    {
        if (state.RevisionHashes.ContainsKey(revision.RevisionId) || revision.BaseRevisionId != parentId
            || !IsValidRevision(revision))
        {
            throw new StoreException(AgentErrorCode.InvalidRunInput);
        }

        if (!TryGetLineageDepth(state, parentId, out var parentDepth))
        {
            throw new StoreException(AgentErrorCode.LineageCycle);
        }

        var depth = parentDepth + 1;
        if (!state.RunSpec.ToolSettings.TryGetAnalyzeLineageDepth(out var maxDepth) || depth > maxDepth)
        {
            throw new StoreException(AgentErrorCode.LineageDepthExceeded);
        }

        var stored = StoreRevision(runDirectory, state, revision);
        return stored with
        {
            AnalyzeVersions = new Dictionary<Guid, AgentAnalyzeVersion>(state.AnalyzeVersions)
            {
                [revision.RevisionId] = new AgentAnalyzeVersion
                {
                    VersionId = revision.RevisionId,
                    ParentVersionId = parentId,
                    BlobHash = stored.RevisionHashes[revision.RevisionId],
                    Source = source,
                    Depth = depth
                }
            }
        };
    }

    private static bool IsValidAnalyzeLineage(AgentRunState state, bool creating)
    {
        var versions = state.AnalyzeVersions;
        if (versions is null)
        {
            return false;
        }

        if (state.RunSpec.Mode != AgentMode.Analyze)
        {
            return versions.Count == 0;
        }

        if (state.InitialRevisionId is not { } initialId || state.CurrentRevisionId != initialId
            || state.Finalization is not null
            || state.RunSpec.ToolSettings is not { } toolSettings
            || !toolSettings.TryGetAnalyzeLineageDepth(out var maxDepth))
        {
            return false;
        }

        if (creating)
        {
            return versions.Count == 0;
        }

        return state.RevisionHashes.ContainsKey(initialId)
            && state.RevisionHashes.Count == versions.Count + 1
            && versions.All(pair => pair.Value is { } version
                && pair.Key != Guid.Empty && pair.Key != initialId && version.VersionId == pair.Key
                && Enum.IsDefined(version.Source)
                && state.RevisionHashes.TryGetValue(pair.Key, out var hash) && version.BlobHash == hash
                && version.Depth >= 1 && version.Depth <= maxDepth
                && TryGetLineageDepth(state, pair.Key, out var depth) && version.Depth == depth);
    }

    private static bool TryGetLineageDepth(AgentRunState state, Guid versionId, out int depth)
    {
        depth = 0;
        var initialId = InitialRevisionId(state);
        var visited = new HashSet<Guid>();
        while (versionId != initialId)
        {
            if (!visited.Add(versionId)
                || !state.AnalyzeVersions.TryGetValue(versionId, out var version) || version is null)
            {
                return false;
            }

            versionId = version.ParentVersionId;
            depth++;
        }

        return true;
    }
}
