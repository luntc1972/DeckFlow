namespace DeckFlow.Core.Agent;

/// <summary>Conservative classification of combo result text.</summary>
public enum AgentComboOutcome
{
    /// <summary>Result text does not establish either classification.</summary>
    OtherOrUnknown = 0,

    /// <summary>All results are recognized resources and none is a win outlet.</summary>
    ResourceOnly = 1,

    /// <summary>At least one reported result explicitly describes a supported win outlet.</summary>
    WinOutcome = 2
}
