namespace DeckFlow.CLI.AgentTools.Rulings;

internal sealed record RulingsSnapshot
{
    /// <summary>Gets the file format version.</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>Gets the rulings waiting to go live.</summary>
    public required IReadOnlyList<WaitingRuling> Suggestions { get; init; }

    /// <summary>Gets the rulings grouped by deck name.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<DeckRuling>> Decks { get; init; }
}
