namespace DeckFlow.Core.Commander;

/// <summary>Describes the result of checking a deck for two-card combos.</summary>
public enum CommanderComboEvidenceStatus
{
    /// <summary>The combo check did not return a result.</summary>
    Unavailable,

    /// <summary>The combo check returned a result with no two-card combos.</summary>
    CheckedNone,

    /// <summary>The combo check returned one or more two-card combos.</summary>
    Found,
}
