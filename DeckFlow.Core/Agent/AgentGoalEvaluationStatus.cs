namespace DeckFlow.Core.Agent;

/// <summary>The outcome of comparing a sealed goal across revisions.</summary>
public enum AgentGoalEvaluationStatus
{
    /// <summary>Evidence cannot support a comparison.</summary>
    Unknown,

    /// <summary>A measurement progressed in the requested direction by the required amount.</summary>
    Improved,

    /// <summary>The measurement did not show qualifying progress or regression.</summary>
    Neutral,

    /// <summary>The measurement regressed within the sealed tolerance.</summary>
    ToleratedRegression,

    /// <summary>The measurement regressed beyond the sealed tolerance.</summary>
    RegressionBeyondTolerance,

    /// <summary>A qualitative or package assessment is available.</summary>
    Assessed
}
