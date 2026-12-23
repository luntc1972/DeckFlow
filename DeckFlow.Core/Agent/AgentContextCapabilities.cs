namespace DeckFlow.Core.Agent;

/// <summary>Capabilities indicated by the sealed run settings.</summary>
/// <param name="AnalysisScoreEnabled">Whether the sealed analysis score flag is explicitly on.</param>
public sealed record AgentContextCapabilities(bool AnalysisScoreEnabled);
