using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>One card row in the current deck.</summary>
/// <param name="Name">The card name.</param>
/// <param name="Quantity">The number of copies.</param>
/// <param name="Zone">The card zone.</param>
/// <param name="TypeGroup">The deck grouping label.</param>
/// <param name="ManaCost">The displayed mana cost.</param>
/// <param name="IsProtected">Whether removal is prohibited, or null when unknown.</param>
/// <param name="IsRequired">Whether the card is required, or null when unknown.</param>
/// <param name="IsChanged">Whether the row changed from the prior revision.</param>
public sealed record AgentDeckCardRow(
    string Name,
    int Quantity,
    AgentZone Zone,
    string TypeGroup,
    string ManaCost,
    bool? IsProtected,
    bool? IsRequired,
    bool IsChanged)
{
    /// <summary>Gets the canonical card ID when known.</summary>
    public Guid? CardId { get; init; }

    /// <summary>Gets the stored card type line.</summary>
    public string? TypeLine { get; init; }

    /// <summary>Gets whether the stored mana cost is unknown.</summary>
    public bool ManaCostUnknown { get; init; }

    /// <summary>Gets the stored role labels.</summary>
    public IReadOnlyList<string>? Roles { get; init; }

    /// <summary>Gets the stored category labels.</summary>
    public IReadOnlyList<string>? Categories { get; init; }
}
