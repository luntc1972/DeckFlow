namespace DeckFlow.Core.Agent;

/// <summary>Verification status of the independent Game Changer cap.</summary>
public enum AgentGameChangerCapStatus
{
    /// <summary>The available evidence cannot establish the cap status.</summary>
    Unknown,

    /// <summary>The known Game Changer quantity is within the cap.</summary>
    Pass,

    /// <summary>The known Game Changer quantity exceeds the cap.</summary>
    Fail
}
