using System.Text.Json;
using System.Text.Json.Serialization;
using DeckFlow.Core.Agent.Workbench;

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
    [JsonConverter(typeof(CardDetailsConverter))]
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
        var (initial, _) = ReadInitial(state, readBlob);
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

    internal static (IReadOnlyDictionary<Guid, AgentRunCatalogCard> Cards, AgentCardDetailState CardDetailState,
        bool CategoryDataAvailable, string? Detail) ReadForRevision(AgentRunState state, Func<string, JsonElement> readBlob)
    {
        var cards = new Dictionary<Guid, AgentRunCatalogCard>();
        var detailState = AgentCardDetailState.Unreadable;
        var categoryDataAvailable = false;
        try
        {
            var (initial, hasMarker) = ReadInitial(state, readBlob);
            if (initial is not null)
            {
                ValidateNames(initial);
                cards = initial.Cards.ToDictionary(entry => entry.Key, entry => hasMarker
                    ? entry.Value
                    : entry.Value with { TypeLine = null, ManaCost = null, Roles = null, Categories = null });
                if (initial.CardDetails is { } marker)
                {
                    detailState = AgentCardDetailState.Available;
                    categoryDataAvailable = marker.CategoryDataAvailable;
                }
                else if (!hasMarker)
                {
                    detailState = AgentCardDetailState.NotStored;
                }
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return (cards, detailState, categoryDataAvailable, exception.GetType().Name);
        }

        string? detail = null;
        foreach (var hash in state.CatalogExtensionHashes)
        {
            try
            {
                var extension = TryRead(readBlob(hash));
                if (extension is null)
                {
                    detail ??= "catalog extension invalid";
                    continue;
                }

                ValidateNames(extension, cards);
                foreach (var (id, card) in extension.Cards)
                {
                    cards.TryAdd(id, card);
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                detail ??= exception.GetType().Name;
            }
        }

        return (cards, detailState, categoryDataAvailable, detail);
    }

    private static void ValidateNames(AgentRunCardCatalog catalog,
        IReadOnlyDictionary<Guid, AgentRunCatalogCard>? knownCards = null)
    {
        if (catalog.Cards is null || catalog.Cards.Any(entry =>
            knownCards?.ContainsKey(entry.Key) != true && entry.Value?.Name is null))
        {
            throw new JsonException();
        }
    }

    private static (AgentRunCardCatalog? Catalog, bool HasMarker) ReadInitial(AgentRunState state,
        Func<string, JsonElement> readBlob)
    {
        // Why: Known non-catalog blobs can contain large evidence payloads and need no catalog probe.
        var excludedHashes = new HashSet<string>(state.CatalogExtensionHashes, StringComparer.Ordinal);
        excludedHashes.UnionWith(state.RevisionHashes.Values);
        excludedHashes.UnionWith(state.RevisionPreviews.Values);
        excludedHashes.UnionWith(state.ObservationCache.Values);
        excludedHashes.UnionWith(state.Decisions.SelectMany(decision => decision.EvidenceHashes));

        foreach (var hash in state.BlobHashes.Except(excludedHashes, StringComparer.Ordinal))
        {
            var blob = readBlob(hash);
            if (TryRead(blob) is { } initial)
            {
                return (initial, blob.EnumerateObject().Any(property =>
                    string.Equals(property.Name, "cardDetails", StringComparison.OrdinalIgnoreCase)));
            }
        }

        return (null, false);
    }

    private sealed class CardDetailsConverter : JsonConverter<AgentRunCardDetails>
    {
        public CardDetailsConverter()
        {
        }

        public override AgentRunCardDetails? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var value = JsonDocument.ParseValue(ref reader);
            if (value.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            bool? available = null;
            foreach (var property in value.RootElement.EnumerateObject())
            {
                if (string.Equals(property.Name, "categoryDataAvailable", StringComparison.OrdinalIgnoreCase))
                {
                    available = property.Value.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        _ => null
                    };
                }
            }

            return available is bool categoryDataAvailable
                ? new AgentRunCardDetails { CategoryDataAvailable = categoryDataAvailable }
                : null;
        }

        public override void Write(Utf8JsonWriter writer, AgentRunCardDetails value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, options);
    }
}
