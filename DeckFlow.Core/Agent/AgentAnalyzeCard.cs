namespace DeckFlow.Core.Agent;

/// <summary>One canonical card entry in the exact deck list.</summary>
public sealed record AgentAnalyzeCard
{
    /// <summary>Stored canonical name, or null when identity could not be verified.</summary>
    public string? Name { get; init; }

    /// <summary>Number of copies in this zone.</summary>
    public required int Quantity { get; init; }

    /// <summary>Deck zone of this entry.</summary>
    public required AgentZone Zone { get; init; }
}
