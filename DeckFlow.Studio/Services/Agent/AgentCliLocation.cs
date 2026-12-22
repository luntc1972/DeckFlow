namespace DeckFlow.Studio.Services.Agent;

/// <summary>Describes the selected CLI path and whether Studio can use it.</summary>
public sealed record AgentCliLocation
{
    /// <summary>Gets the CLI path Studio would run, or an empty string if the path is unknown.</summary>
    public required string Path { get; init; }

    /// <summary>Gets the source of the selected path.</summary>
    public required AgentCliPathSource Source { get; init; }

    /// <summary>Gets whether the selected path points to an existing file and can be used.</summary>
    public required bool IsUsable { get; init; }

    /// <summary>Gets the owner-facing explanation when the path cannot be used.</summary>
    public string? Problem { get; init; }
}
