using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>
/// A user requirement for cards and verified package conditions.
/// </summary>
public sealed record AgentRequiredPackage
{
    /// <summary>Stable package identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Required canonical card quantities and zones.</summary>
    public IReadOnlyList<AgentCardQuantity> Cards { get; init; } = Array.Empty<AgentCardQuantity>();

    /// <summary>Conditions that must be verified by evidence, not executable text.</summary>
    public IReadOnlyList<string> RequiredConditions { get; init; } = Array.Empty<string>();

    /// <summary>Require a complete Spellbook witness instead of treating the seal as package evidence.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RequiresSpellbookEvidence { get; init; }
}
