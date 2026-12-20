namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Represents the name and quantity in the CLI import body.</summary>
public sealed record AgentImportCard
{
    /// <summary>Gets the card name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the card quantity.</summary>
    public int Quantity { get; init; }
}
