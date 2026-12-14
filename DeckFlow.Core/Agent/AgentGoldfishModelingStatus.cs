namespace DeckFlow.Core.Agent;

/// <summary>How much of a card's Oracle text the goldfish model covers.</summary>
public enum AgentGoldfishModelingStatus
{
    /// <summary>No effect was modeled, or an ambiguous clause excluded the entire card.</summary>
    Unmodeled,

    /// <summary>Some effects were modeled and some text remained uncovered.</summary>
    PartiallyModeled,

    /// <summary>At least one effect was modeled and no text remained uncovered.</summary>
    FullyModeled
}
