namespace DeckFlow.Core.Goldfish;

/// <summary>Play style represented by a simulated Commander opponent.</summary>
public enum PodArchetype
{
    /// <summary>Applies early combat pressure.</summary>
    Aggro,
    /// <summary>Develops a board and trades resources.</summary>
    Midrange,
    /// <summary>Aims for an early decisive win attempt.</summary>
    Combo,
    /// <summary>Uses more answers and attempts to win later.</summary>
    Control,
}
