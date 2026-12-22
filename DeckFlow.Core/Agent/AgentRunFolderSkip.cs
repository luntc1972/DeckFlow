namespace DeckFlow.Core.Agent;

/// <summary>Describes a folder skipped while listing agent runs.</summary>
public sealed record AgentRunFolderSkip
{
    /// <summary>Gets the name of the skipped folder.</summary>
    public required string FolderName { get; init; }

    /// <summary>Gets the reason the folder was skipped.</summary>
    public required string Reason { get; init; }
}
