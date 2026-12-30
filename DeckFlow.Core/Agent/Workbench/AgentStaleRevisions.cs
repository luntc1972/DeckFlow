namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies the run and proposal revisions in a stale decision.</summary>
/// <param name="CurrentRevisionId">The run's current revision.</param>
/// <param name="BaseRevisionId">The revision the proposal was made against.</param>
public sealed record AgentStaleRevisions(Guid CurrentRevisionId, Guid BaseRevisionId)
{
    /// <summary>Describes a stale decision using the supplied revision identifiers or labels.</summary>
    public static string Describe(string current, string baseRevision) =>
        $"The run moved to {current}. This proposal was made against {baseRevision}.";
}
