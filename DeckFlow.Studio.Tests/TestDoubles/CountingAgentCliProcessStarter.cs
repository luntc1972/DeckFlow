using System.Diagnostics;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.TestDoubles;

internal sealed class CountingAgentCliProcessStarter : IAgentCliProcessStarter, IAsyncDisposable
{
    private readonly SystemAgentCliProcessStarter _starter = new();
    private readonly List<string[]> _arguments = [];
    private IAgentCliProcess? _lastProcess;

    internal IReadOnlyList<string[]> Arguments => _arguments;

    internal int Count => _arguments.Count;

    /// <inheritdoc />
    public IAgentCliProcess Start(ProcessStartInfo startInfo)
    {
        var arguments = startInfo.ArgumentList.ToArray();
        var process = _starter.Start(startInfo);
        _lastProcess = process;
        _arguments.Add(arguments);
        return process;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_lastProcess is not { } process)
        {
            return;
        }

        process.KillTree();
        try
        {
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(AgentRealCli.ProcessTimeout);
        }
        catch (InvalidOperationException)
        {
            // The production runner already released the process.
        }
    }
}
