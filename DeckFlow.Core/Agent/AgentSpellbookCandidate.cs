namespace DeckFlow.Core.Agent;

/// <summary>A provider row with card IDs already bound for a sealed package.</summary>
public sealed record AgentSpellbookCandidate
{
    /// <summary>ID of the sealed package.</summary>
    public string PackageId { get; init; } = string.Empty;

    /// <summary>Provider variant row.</summary>
    public AgentComboPath Path { get; init; } = new();
}
