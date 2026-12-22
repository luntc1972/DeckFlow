using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>The Workbench classification of a CLI reply.</summary>
/// <param name="Outcome">The classified outcome.</param>
/// <param name="ErrorCode">The recognized agent error code, if applicable.</param>
internal sealed record AgentCliMappedOutcome(AgentWorkbenchOutcome Outcome, AgentErrorCode? ErrorCode);
