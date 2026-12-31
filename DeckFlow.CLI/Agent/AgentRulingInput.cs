namespace DeckFlow.CLI.Agent;

internal sealed record AgentRulingInput
{
    private Guid _cardId;

    /// <summary>Gets the requested action.</summary>
    public required string Action { get; init; }

    /// <summary>Gets the card id to use for a save.</summary>
    public Guid CardId
    {
        get => _cardId;
        init
        {
            _cardId = value;
            HasCardId = true;
        }
    }

    /// <summary>Gets the scope to use for a save.</summary>
    public string Scope { get; init; } = null!;

    /// <summary>Gets the role keys to add.</summary>
    public string[] Add { get; init; } = null!;

    /// <summary>Gets the role keys to remove.</summary>
    public string[] Remove { get; init; } = null!;

    /// <summary>Gets the reason supplied for a save.</summary>
    public string Reason { get; init; } = null!;

    // Why: JSON rejects explicit nulls for save fields. Null defaults track omitted reference fields,
    // and HasCardId tracks whether cardId was supplied even when it is the empty GUID.
    internal bool HasSaveFields => HasCardId || Scope is not null || Add is not null || Remove is not null || Reason is not null;

    internal bool HasCardId { get; private init; }
}
