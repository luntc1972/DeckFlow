using System.Security.Cryptography;

namespace DeckFlow.Core.Agent;

/// <summary>Provides the common agent content hash to Core and CLI callers.</summary>
public static class AgentHash
{
    /// <summary>Returns lowercase SHA-256 hex for callers that share agent content hashes with Core.</summary>
    public static string Sha256(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
