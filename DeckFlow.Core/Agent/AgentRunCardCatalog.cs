using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>A stored catalog of cards and validation facts for an agent run.</summary>
/// <param name="Kind">The stored blob kind.</param>
/// <param name="Cards">The cards indexed by canonical Scryfall card ID.</param>
public sealed record AgentRunCardCatalog(string Kind, IReadOnlyDictionary<Guid, AgentRunCatalogCard> Cards)
{
    /// <summary>The kind of a stored agent run card catalog blob.</summary>
    public const string BlobKind = "deckflow.agent.card-catalog.v2";

    /// <summary>
    /// Gets the card details marker. Only its absence from the initial catalog identifies an old run (D-02).
    /// Per-card values may be missing in any run.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentRunCardDetails? CardDetails { get; init; }

    private static readonly JsonSerializerOptions Stored = new(JsonSerializerDefaults.Web);

    /// <summary>Reads a catalog from a blob with the matching kind, or returns null for another blob kind.</summary>
    public static AgentRunCardCatalog? TryRead(JsonElement blob) =>
        blob.ValueKind == JsonValueKind.Object && blob.TryGetProperty("kind", out var kind)
            && kind.ValueKind == JsonValueKind.String && kind.GetString() == BlobKind
            ? blob.Deserialize<AgentRunCardCatalog>(Stored)
            : null;

    /// <summary>Merges the initial catalog and extensions in order, or returns null for an extension with the wrong kind.</summary>
    public static IReadOnlyDictionary<Guid, AgentRunCatalogCard>? Merge(AgentRunState state, Func<string, JsonElement> readBlob)
    {
        // Why: Known non-catalog blobs can contain large evidence payloads and need no catalog probe.
        var excludedHashes = new HashSet<string>(state.CatalogExtensionHashes, StringComparer.Ordinal);
        excludedHashes.UnionWith(state.RevisionHashes.Values);
        excludedHashes.UnionWith(state.RevisionPreviews.Values);
        excludedHashes.UnionWith(state.ObservationCache.Values);
        excludedHashes.UnionWith(state.Decisions.SelectMany(decision => decision.EvidenceHashes));

        var initial = state.BlobHashes.Except(excludedHashes, StringComparer.Ordinal)
            .Select(hash => TryRead(readBlob(hash))).FirstOrDefault(snapshot => snapshot is not null);
        var cards = initial is null
            ? new Dictionary<Guid, AgentRunCatalogCard>()
            : new Dictionary<Guid, AgentRunCatalogCard>(initial.Cards);
        foreach (var hash in state.CatalogExtensionHashes)
        {
            var extension = TryRead(readBlob(hash));
            if (extension is null)
            {
                return null;
            }

            foreach (var (id, card) in extension.Cards)
            {
                cards.TryAdd(id, card);
            }
        }

        return cards;
    }
}
