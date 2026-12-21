using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Core.Integration;

namespace DeckFlow.CLI.Agent;

/// <summary>Supplies empty EDH Top 16 results without external requests in sealed runs.</summary>
internal sealed class AgentObservationEdhTop16(Action<string> onSuppressed) : IEdhTop16Client
{
    /// <inheritdoc />
    public Task<IReadOnlyList<EdhTop16Entry>> SearchCommanderEntriesAsync(string commanderName,
        CedhMetaTimePeriod timePeriod, CedhMetaSortBy sortBy, int minEventSize, int? maxStanding, int count,
        CancellationToken cancellationToken = default) => Unavailable(cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<EdhTop16Entry>> GetTopArchetypesAsync(int count, CancellationToken cancellationToken = default) =>
        Unavailable(cancellationToken);

    private Task<IReadOnlyList<EdhTop16Entry>> Unavailable(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        onSuppressed("EDH Top 16 data was suppressed.");
        return Task.FromResult<IReadOnlyList<EdhTop16Entry>>([]);
    }
}
