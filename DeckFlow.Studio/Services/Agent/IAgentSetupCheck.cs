namespace DeckFlow.Studio.Services.Agent;

/// <summary>Checks the Workbench setup using filesystem information.</summary>
internal interface IAgentSetupCheck
{
    /// <summary>Evaluates the current Workbench setup.</summary>
    AgentSetupResult Check();
}
