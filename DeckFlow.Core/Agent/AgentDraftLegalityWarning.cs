namespace DeckFlow.Core.Agent;

/// <summary>A nonfatal Commander legality diagnostic for a draft.</summary>
public sealed record AgentDraftLegalityWarning
{
    /// <summary>The stable diagnostic code.</summary>
    public required string Code { get; init; }

    /// <summary>The affected card names in input order.</summary>
    public required IReadOnlyList<string> Cards { get; init; }

    /// <summary>The counted deck size for a deck-size warning.</summary>
    public long? Total { get; init; }
}
