namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Where the CLI reads category knowledge from and the owner key it presents.
/// </summary>
public sealed class CategoryKnowledgeApiClientOptions
{
    /// <summary>Site base URL, e.g. https://www.deckflow.gg.</summary>
    public required Uri BaseUrl { get; init; }

    /// <summary>Owner agent key sent in the key header. Never logged.</summary>
    public required string ApiKey { get; init; }
}
