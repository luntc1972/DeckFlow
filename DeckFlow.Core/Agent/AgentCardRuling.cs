namespace DeckFlow.Core.Agent;

/// <summary>A dated Scryfall ruling.</summary>
public sealed record AgentCardRuling
{
    /// <summary>Publication date as reported by Scryfall.</summary>
    public string? PublishedAt { get; init; }

    /// <summary>Ruling source as reported by Scryfall.</summary>
    public string? Source { get; init; }

    /// <summary>Ruling comment, or null if omitted by the provider.</summary>
    public string? Comment { get; init; }
}
