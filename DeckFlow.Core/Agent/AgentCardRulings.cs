namespace DeckFlow.Core.Agent;

/// <summary>Available rulings for a canonical card, including a known empty list.</summary>
public sealed record AgentCardRulings
{
    /// <summary>Rulings in provider order.</summary>
    public IReadOnlyList<AgentCardRuling> Items { get; init; } = [];

    /// <summary>Whether the ruling count or any ruling comment was truncated.</summary>
    public bool Truncated { get; init; }
}
