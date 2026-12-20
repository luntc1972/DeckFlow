namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Carries the deck body for an owner-authorized Analyze import.</summary>
public sealed record AgentImportRequest
{
    /// <summary>Gets the target run ID.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Gets the commander entries.</summary>
    public required IReadOnlyList<AgentImportCard> Commanders { get; init; }

    /// <summary>Gets the main deck entries.</summary>
    public required IReadOnlyList<AgentImportCard> Cards { get; init; }

    /// <summary>Checks the required run ID.</summary>
    public string? Validate() => RunId == Guid.Empty ? "Run ID must be nonempty." : null;
}
