namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Carries a URL or inline decklist text for drafting.</summary>
public sealed record AgentDraftRunSpecRequest
{
    /// <summary>Gets how to interpret the source.</summary>
    public required AgentDraftDeckSourceKind SourceKind { get; init; }

    /// <summary>Gets the URL or inline decklist text.</summary>
    public required string Source { get; init; }

    /// <summary>Validates the selected source. Pass decklist text through standard input.</summary>
    public string? Validate() => SourceKind switch
    {
        AgentDraftDeckSourceKind.Url when Source?.Any(char.IsControl) == true =>
            "Deck URL must not contain control characters.",
        _ when string.IsNullOrWhiteSpace(Source) => "Deck source is required.",
        AgentDraftDeckSourceKind.Url when Uri.TryCreate(Source, UriKind.Absolute, out var uri)
            && uri.Scheme is "https" or "http" => null,
        AgentDraftDeckSourceKind.Url => "Deck source must be an HTTP or HTTPS URL.",
        AgentDraftDeckSourceKind.DecklistText => null,
        _ => "Deck source kind is unsupported."
    };
}
