namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Classifies owner or review feedback.</summary>
public enum AgentFeedbackKind
{
    /// <summary>A reason for accepting a proposal.</summary>
    AcceptReason,

    /// <summary>A reason for rejecting a proposal.</summary>
    RejectReason,

    /// <summary>A correction to a role.</summary>
    RoleCorrection,

    /// <summary>A missing combo.</summary>
    MissingCombo,

    /// <summary>A reported game result.</summary>
    GameResult
}
