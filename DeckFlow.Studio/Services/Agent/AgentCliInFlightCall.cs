namespace DeckFlow.Studio.Services.Agent;

/// <summary>Describes an admitted CLI call.</summary>
/// <param name="OperationId">The caller-supplied operation identifier.</param>
/// <param name="RunId">The run targeted by the call.</param>
/// <param name="Command">The CLI command being run.</param>
/// <param name="StartedAt">The time the call started.</param>
public sealed record AgentCliInFlightCall(Guid OperationId, Guid RunId, string Command, DateTimeOffset StartedAt)
{
    /// <summary>Gets the process exit code when the wait for exit succeeded.</summary>
    public int? ExitCode { get; internal set; }
}
