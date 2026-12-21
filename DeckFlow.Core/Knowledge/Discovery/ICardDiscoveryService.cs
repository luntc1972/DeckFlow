namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>Discovers role-matching cards for a commander or deck.</summary>
public interface ICardDiscoveryService
{
    /// <summary>Searches, filters, classifies, and ranks candidates.</summary>
    Task<CardDiscoveryResult> DiscoverAsync(CardDiscoveryRequest request, CancellationToken cancellationToken = default);
}
