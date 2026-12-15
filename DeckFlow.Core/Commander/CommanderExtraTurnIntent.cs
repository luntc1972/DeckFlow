namespace DeckFlow.Core.Commander;

/// <summary>Describes the evidence for a multi-extra-turn plan.</summary>
public enum CommanderExtraTurnIntent
{
    /// <summary>The caller did not declare a plan and fewer than two listed cards were found.</summary>
    Unknown,

    /// <summary>At least two listed extra-turn cards were found without a declared plan.</summary>
    Inferred,

    /// <summary>The caller explicitly declared a multi-extra-turn plan.</summary>
    Declared,
}
