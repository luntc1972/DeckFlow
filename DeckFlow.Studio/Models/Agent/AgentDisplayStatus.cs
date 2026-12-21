namespace DeckFlow.Studio.Models.Agent;

/// <summary>Display vocabulary for evaluation and evidence.</summary>
public enum AgentDisplayStatus
{
    /// <summary>The evaluation passed.</summary>
    Pass,

    /// <summary>The evaluation failed.</summary>
    Fail,

    /// <summary>The available evidence cannot establish a result.</summary>
    Unknown,

    /// <summary>The evaluation does not apply.</summary>
    NotApplicable,

    /// <summary>The non-final revision has an inherited violation.</summary>
    Inherited,

    /// <summary>The measurement has incomplete evidence and may change.</summary>
    Provisional,

    /// <summary>A measured result met its bounds without measured improvement.</summary>
    NoMeasuredImprovement,

    /// <summary>The measurement succeeded and returned no data.</summary>
    NoData,

    /// <summary>The measurement was unavailable.</summary>
    Unavailable,

    /// <summary>A qualitative judgment was recorded.</summary>
    Assessed
}
