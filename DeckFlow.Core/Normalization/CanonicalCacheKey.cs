using System.Security.Cryptography;
using System.Text.Json;

namespace DeckFlow.Core.Normalization;

/// <summary>Computes deterministic SHA-256 cache keys over already-normalized field bags.</summary>
public static class CanonicalCacheKey
{
    private static readonly JsonSerializerOptions DeterministicJsonOptions = new()
    {
        WriteIndented = false
    };

    /// <summary>Computes the canonical SHA-256 cache key for a caller-supplied field bag.</summary>
    /// <param name="fieldBag">The already-normalized, service-specific field bag to hash.</param>
    /// <returns>A lowercase 64-character SHA-256 hex string.</returns>
    public static string Compute(object fieldBag)
    {
        ArgumentNullException.ThrowIfNull(fieldBag);

        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(fieldBag, DeterministicJsonOptions);
        var hashBytes = SHA256.HashData(jsonBytes);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }
}
