using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Returns queued CLI results and captures each invocation.</summary>
internal sealed class FakeAgentCliRunner : IAgentCliRunner
{
    private readonly Queue<Task<AgentCliRunResult>> _results = new();

    internal List<AgentCliInvocation> Invocations { get; } = [];

    internal void Enqueue(AgentCliRunResult result) => Enqueue(Task.FromResult(result));

    internal void Enqueue(Task<AgentCliRunResult> result) => _results.Enqueue(result);

    /// <inheritdoc />
    public async Task<AgentCliRunResult> RunAsync(AgentCliInvocation invocation, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Invocations.Add(invocation);
        var result = await _results.Dequeue().WaitAsync(cancellationToken);
        return result with { OperationId = invocation.OperationId };
    }
}
