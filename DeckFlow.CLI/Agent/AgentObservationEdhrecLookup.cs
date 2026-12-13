using DeckFlow.Core.Integration;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentObservationEdhrecLookup : IEdhrecCardLookup
{
    public Task<IReadOnlyList<string>> LookupCategoriesAsync(string cardName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<string>>([]);
    }
}
