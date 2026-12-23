namespace DeckFlow.Core.Analysis.Packets;

/// <summary>Coverage of the included-combo lookup used by the score.</summary>
public enum AnalysisComboDataCoverage
{
    /// <summary>The lookup's completeness could not be determined.</summary>
    Unknown,

    /// <summary>The scan covered all included combos.</summary>
    Complete,

    /// <summary>The scan omitted some included combos.</summary>
    Incomplete,

    /// <summary>No lookup result was available.</summary>
    Unavailable,
}
