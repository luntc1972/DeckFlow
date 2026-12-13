using DeckFlow.Core.Integration;

namespace DeckFlow.CLI.Agent;

/// <summary>Supplies empty EDHREC card categories without external requests in sealed runs.</summary>
internal sealed class AgentObservationEdhrecLookup(Action<string> onSuppressed) : IEdhrecCardLookup
{
    /// <inheritdoc />
    public Task<IReadOnlyList<string>> LookupCategoriesAsync(string cardName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        onSuppressed("EDHREC card categories were suppressed.");
        return Task.FromResult<IReadOnlyList<string>>([]);
    }
}
