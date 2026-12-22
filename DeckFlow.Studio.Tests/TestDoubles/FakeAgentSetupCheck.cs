using DeckFlow.Core.Agent;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests;

internal sealed class FakeAgentSetupCheck(AgentSetupResult first, params AgentSetupResult[] remaining) : IAgentSetupCheck
{
    private readonly Queue<AgentSetupResult> _remaining = new(remaining);
    private AgentSetupResult _current = first;

    internal int Calls { get; private set; }

    /// <inheritdoc />
    public AgentSetupResult Check()
    {
        Calls++;
        var result = _current;
        if (_remaining.TryDequeue(out var next))
        {
            _current = next;
        }

        return result;
    }

    internal static AgentSetupResult Ready(string runRoot) =>
        new([], runRoot, "Local NTFS", AgentRunRootVolume.LocalFixedNtfs,
            new() { Path = @"C:\DeckFlow\deckflow.exe", Source = AgentCliPathSource.Default, IsUsable = true },
            DateTimeOffset.UnixEpoch);

    internal static AgentSetupResult NotReady(string runRoot, AgentCliPathSource source = AgentCliPathSource.Default)
    {
        var ready = Ready(runRoot);
        return ready with
        {
            Problems = [new(AgentSetupProblemKind.RunRootNotSet, "Set MTG_DATA_DIR.")],
            Volume = null,
            VolumeLabel = "Not checked",
            Cli = ready.Cli with { Source = source }
        };
    }
}
