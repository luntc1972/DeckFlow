using System.Text.Json;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

internal static class AgentReadAssert
{
    /// <summary>
    /// Compares canonical JSON because AgentRunState.Equals compares Reservations, ObservationHealth,
    /// ObservationCache, RevisionHashes, IntentRevisions, Decisions, BlobHashes, and CatalogExtensionHashes
    /// by reference (AgentRunState.cs:93-118). Independent reads of an unchanged state are not record-equal.
    /// </summary>
    internal static void SameCanonicalJson<T>(T expected, T actual)
    {
        var expectedBytes = AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(expected, AgentRunStore.JsonOptions));
        var actualBytes = AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(actual, AgentRunStore.JsonOptions));
        Assert.Equal(expectedBytes, actualBytes);
    }
}
