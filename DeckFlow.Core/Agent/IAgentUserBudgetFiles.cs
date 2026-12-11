namespace DeckFlow.Core.Agent;

/// <summary>
/// Trusted boundary for reading a user-authored budget file; no file I/O in the domain.
/// </summary>
public interface IAgentUserBudgetFiles
{
    /// <summary>Returns the parsed user budget and fingerprint, or null when the file is absent.</summary>
    AgentUserBudgetFile? Read(string path);
}
