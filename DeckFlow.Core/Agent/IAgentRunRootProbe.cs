namespace DeckFlow.Core.Agent;

/// <summary>Identifies the volume that contains a fully qualified run root.</summary>
public interface IAgentRunRootProbe
{
    /// <summary>Returns the volume classification for the given full path.</summary>
    AgentRunRootVolume GetVolume(string fullPath);
}
