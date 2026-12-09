namespace DeckFlow.CLI.AgentTools;

/// <summary>Process exit codes for agent tool envelopes.</summary>
public static class AgentToolExitCodes
{
    /// <summary>The tool succeeded, including valid empty results.</summary>
    public const int Ok = 0;

    /// <summary>Category knowledge could not be obtained.</summary>
    public const int KnowledgeUnavailable = 3;

    /// <summary>Input, execution, or serialization failed.</summary>
    public const int ToolError = 4;
}
