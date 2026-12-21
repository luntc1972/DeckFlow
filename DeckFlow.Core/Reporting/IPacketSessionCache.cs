namespace DeckFlow.Core.Reporting;

/// <summary>
/// Dedicated packet-result session cache contract. The Web host supplies the bounded
/// <c>PacketSessionCache</c>; Core workflows depend only on this abstraction.
/// </summary>
public interface IPacketSessionCache
{
    /// <summary>
    /// Attempts to retrieve a previously cached packet result.
    /// </summary>
    /// <typeparam name="TResult">The result reference type expected by the caller.</typeparam>
    /// <param name="key">The 64-character packet cache key.</param>
    /// <param name="result">The cached packet result when the lookup succeeds; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> on a typed cache hit; otherwise <see langword="false"/>.</returns>
    bool TryGet<TResult>(string key, out TResult? result) where TResult : class;

    /// <summary>
    /// Stores a packet result with the caller-supplied size estimate.
    /// </summary>
    /// <typeparam name="TResult">The result reference type being cached.</typeparam>
    /// <param name="key">The 64-character packet cache key.</param>
    /// <param name="result">The packet result to cache.</param>
    /// <param name="sizeBytes">The estimated payload size in bytes used for capacity accounting.</param>
    void Set<TResult>(string key, TResult result, int sizeBytes) where TResult : class;
}
