using DeckFlow.Core.Integration.Scryfall;

namespace DeckFlow.CLI.Agent;

/// <summary>Supplies empty Scryfall Tagger results without external requests in sealed runs.</summary>
internal sealed class AgentObservationTaggerLookup(Action<string> onSuppressed) : IScryfallTaggerLookupService
{
    /// <inheritdoc />
    public Task<IReadOnlyList<string>> LookupOracleTagsAsync(string cardName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        onSuppressed("Scryfall Tagger data was suppressed.");
        return Task.FromResult<IReadOnlyList<string>>([]);
    }
}
