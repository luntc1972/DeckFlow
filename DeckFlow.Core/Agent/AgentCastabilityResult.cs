using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>The mean on-curve percentage and its spell rows, or a reason for omitting the goal.</summary>
public sealed record AgentCastabilityResult
{
    /// <summary>Mean on-curve cast percentage on a 0–100 scale.</summary>
    public decimal? Value { get; init; }

    /// <summary>Simulation rows for the eligible spells.</summary>
    public IReadOnlyList<CardCastability> Rows { get; init; } = [];

    /// <summary>Reason the goal could not be measured.</summary>
    public string? OmissionReason { get; init; }
}
