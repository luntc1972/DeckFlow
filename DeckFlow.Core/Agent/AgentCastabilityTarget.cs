using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>A cast target with its intent and unchanged manabase castability row.</summary>
public sealed record AgentCastabilityTarget
{
    /// <summary>The canonical ID of the assessed card.</summary>
    public required Guid CardId { get; init; }

    /// <summary>The cast intent, including conditional and unknown targets.</summary>
    public required AgentCastIntent CastIntent { get; init; }

    /// <summary>The raw manabase castability result.</summary>
    public required CardCastability RawCastability { get; init; }
}
