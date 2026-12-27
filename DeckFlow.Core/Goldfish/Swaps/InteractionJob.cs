namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Jobs a card can perform during interaction.</summary>
[Flags]
public enum InteractionJob
{
    /// <summary>No interaction job.</summary>
    None = 0,
    /// <summary>Stops a spell on the stack.</summary>
    StopSpell = 1,
    /// <summary>Answers an individual permanent.</summary>
    RemoveOne = 2,
    /// <summary>Answers multiple permanents at once.</summary>
    ClearBoard = 4,
    /// <summary>Protects the player or their permanents.</summary>
    ProtectOwn = 8
}
