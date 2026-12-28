namespace DeckFlow.CLI.AgentTools.Rulings;

internal sealed record WaitingRuling
{
    /// <summary>Gets the entry in the live exception format.</summary>
    public required RulingException Exception { get; init; }

    /// <summary>Gets the save time in UTC.</summary>
    public required DateTimeOffset SavedAtUtc { get; init; }

    /// <summary>Gets the originating deck, if any.</summary>
    public required string? DeckName { get; init; }

    /// <summary>Gets whether the card name was checked.</summary>
    public required bool NameChecked { get; init; }
}
