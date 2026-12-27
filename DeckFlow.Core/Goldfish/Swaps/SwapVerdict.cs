namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>The recommendation for a proposed card swap.</summary>
public enum SwapVerdict
{
    /// <summary>The swap is supported by the evidence.</summary>
    Change,
    /// <summary>The swap is faster but gives something up.</summary>
    FasterYourCall,
    /// <summary>The decision depends on which tradeoff matters to the player.</summary>
    YourCall,
    /// <summary>No meaningful difference was established.</summary>
    NoRealDifference,
    /// <summary>The swap performed worse.</summary>
    Worse,
    /// <summary>The available evidence does not settle the decision.</summary>
    CannotTell,
    /// <summary>The proposed variant did not reach confirmation.</summary>
    NotConfirmed
}
