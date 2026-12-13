namespace DeckFlow.CLI.Agent;

/// <summary>Stable exit codes for the agent session command group.</summary>
public static class AgentCommandExitCodes
{
    /// <summary>The command succeeded.</summary>
    public const int Ok = 0;

    /// <summary>The command arguments or JSON input were malformed.</summary>
    public const int MalformedInput = 2;

    /// <summary>A run, authorization, or domain rule rejected the command.</summary>
    public const int Rejected = 4;

    /// <summary>The run's budget or deadline was exhausted.</summary>
    public const int Exhausted = 5;

    /// <summary>An unexpected local execution failure prevented a result.</summary>
    public const int ExecutionFailure = 6;
}
