namespace DeckFlow.Studio.Services.Agent;

/// <summary>Identifies the CLI response envelope to expect.</summary>
internal enum AgentCliEnvelopeFamily
{
    /// <summary>Uses the agent command envelope.</summary>
    Agent,

    /// <summary>Uses the tool command envelope.</summary>
    Tool
}
