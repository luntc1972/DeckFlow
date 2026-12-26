using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>
/// Rules facts needed to verify individual and paired commander eligibility.
/// Null denotes unavailable evidence; empty text or an empty list denotes known absence.
/// </summary>
public sealed record AgentCommanderFacts
{
    /// <summary>The rules type line.</summary>
    public string? TypeLine { get; init; }

    /// <summary>Whether the front face has a power/toughness box, or null when unknown.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? HasPowerToughness { get; init; }

    /// <summary>Card-level Oracle text; empty when all rules text resides on known faces.</summary>
    public string? OracleText { get; init; }

    /// <summary>Known keyword abilities.</summary>
    public IReadOnlyList<string>? Keywords { get; init; }

    /// <summary>Oracle text of each face, or an empty list for a card without faces.</summary>
    public IReadOnlyList<string?>? FaceTexts { get; init; }
}
