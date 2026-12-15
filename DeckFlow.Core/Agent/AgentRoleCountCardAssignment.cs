namespace DeckFlow.Core.Agent;

/// <summary>A card's resolution status and final role assignment.</summary>
public sealed record AgentRoleCountCardAssignment
{
    /// <summary>Whether the card was resolved during role assignment.</summary>
    public required bool Resolved { get; init; }

    /// <summary>The final role keys assigned to the card.</summary>
    public required IReadOnlySet<string> Roles { get; init; }
}
