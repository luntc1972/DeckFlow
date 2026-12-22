namespace DeckFlow.Studio.Services.Agent;

/// <summary>Identifies how Studio selected the CLI path.</summary>
public enum AgentCliPathSource
{
    /// <summary>The executable next to Studio.</summary>
    Default,

    /// <summary>The path supplied in the Workbench configuration.</summary>
    Override
}
