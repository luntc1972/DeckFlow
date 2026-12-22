namespace DeckFlow.Studio.Services.Agent;

/// <summary>Runs agent CLI calls and tracks admitted mutations.</summary>
internal interface IAgentCliRunner
{
    /// <summary>Starts the requested invocation and returns its caller-visible outcome.</summary>
    Task<AgentCliRunResult> RunAsync(AgentCliInvocation invocation, CancellationToken cancellationToken = default);
}
