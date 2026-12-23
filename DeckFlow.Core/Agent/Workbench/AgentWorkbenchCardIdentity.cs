using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes the card identity stored under a canonical ID in the run spec.</summary>
public sealed record AgentWorkbenchCardIdentity
{
    /// <summary>Gets the canonical card name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the deck owner's categories for this card, when present (D-05).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Categories { get; init; }
}
