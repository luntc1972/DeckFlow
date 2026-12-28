namespace DeckFlow.CLI.AgentTools.Rulings;

internal sealed record RulingException
{
    /// <summary>Gets the card name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the roles to add.</summary>
    public required IReadOnlyList<string> Add { get; init; }

    /// <summary>Gets the roles to remove.</summary>
    public required IReadOnlyList<string> Remove { get; init; }

    /// <summary>Gets the reason for the override.</summary>
    public required string Reason { get; init; }
}
