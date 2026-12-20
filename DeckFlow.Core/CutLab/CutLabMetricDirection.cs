namespace DeckFlow.Core.CutLab;

/// <summary>Visual delta direction for one Cut Lab metric.</summary>
public enum CutLabMetricDirection
{
    /// <summary>The metric increased after the proposal.</summary>
    Up,

    /// <summary>The metric decreased after the proposal.</summary>
    Down,

    /// <summary>The metric did not move meaningfully.</summary>
    None,
}
