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

    private static void EnsurePreviewBase(AgentRunState state, Guid baseId)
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

    private AgentRunState StoreAnalyzePreview(string runDirectory, AgentRunState state, AgentRevisionPreview preview)
    {
        var revision = preview.Candidate.Revision;
        var parentId = preview.Changes.BaseRevisionId;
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
                    Source = AgentAnalyzeVersionSource.Preview,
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
