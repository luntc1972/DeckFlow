namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>Fetches a bounded set of candidate cards.</summary>
public interface ICardDiscoveryProvider
{
    /// <summary>Searches for cards matching the discovery filters.</summary>
    Task<DiscoverySearchPage> SearchAsync(DiscoveryQuery query, CancellationToken cancellationToken = default);
}
