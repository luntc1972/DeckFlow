namespace DeckFlow.Core.Agent;

/// <summary>A preflight rejection for an invalid sealed goldfish setting.</summary>
/// <param name="Reason">Why validation failed.</param>
/// <param name="ParameterName">The name of the rejected parameter or seed setting.</param>
public sealed record AgentGoldfishSettingsRejection(
    AgentGoldfishSettingsRejectionReason Reason,
    string ParameterName);
