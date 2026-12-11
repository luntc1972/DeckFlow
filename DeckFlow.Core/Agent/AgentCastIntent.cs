namespace DeckFlow.Core.Agent;

/// <summary>
/// P0 intent for casting a card.
/// </summary>
public enum AgentCastIntent
{
    /// <summary>Cast intent unknown.</summary>
    Unknown = 0,

    /// <summary>Normally cast.</summary>
    Normal = 1,

    /// <summary>Cast only in specific circumstances.</summary>
    Conditional = 2,

    /// <summary>Not intended to be cast.</summary>
    Never = 3
}
