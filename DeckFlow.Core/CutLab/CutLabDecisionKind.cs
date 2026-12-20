namespace DeckFlow.Core.CutLab;

/// <summary>Persisted decision kind for one recorded cut-round outcome.</summary>
public enum CutLabDecisionKind
{
    /// <summary>The proposed cut was accepted.</summary>
    Accepted,

    /// <summary>The proposed cut was rejected.</summary>
    Rejected,

    /// <summary>The proposed cut was deferred for a later loop-around pass.</summary>
    Deferred,
}
